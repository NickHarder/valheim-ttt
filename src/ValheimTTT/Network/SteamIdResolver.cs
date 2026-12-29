using System;
using System.Runtime.CompilerServices;
using System.Text;
using Splatform;

namespace ValheimTTT.Network
{
    public static class SteamIdResolver
    {
        private const string SteamPrefix = "Steam_";
        private const ulong SyntheticIdFlag = 0x8000_0000_0000_0000UL;
        private const ulong Fnv1a64OffsetBasis = 14695981039346656037UL;
        private const ulong Fnv1a64Prime = 1099511628211UL;

        /// <summary>
        /// Pure-C# helper that strips Valheim 1.0's "Steam_" PlatformUserID prefix.
        /// Contains zero Unity or Valheim assembly references so it runs in net8.0/net11.0 unit tests.
        /// </summary>
        public static string StripSteamPrefix(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string trimmed = raw!.Trim();
            if (trimmed.StartsWith(SteamPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring(SteamPrefix.Length).Trim();
            }

            return trimmed;
        }

        /// <summary>
        /// Pure-C# deterministic synthetic 64-bit ID generator for non-numeric Crossplay/PlayFab platform IDs.
        /// Always sets bit 63 (<c>0x8000_0000_0000_0000</c>) so it never collides with SteamID64 values.
        /// </summary>
        public static ulong ComputeSyntheticId(string rawPlatformId)
        {
            if (string.IsNullOrWhiteSpace(rawPlatformId))
            {
                return 0UL;
            }

            byte[] bytes = Encoding.UTF8.GetBytes(rawPlatformId.Trim());
            ulong hash = Fnv1a64OffsetBasis;
            for (int i = 0; i < bytes.Length; i++)
            {
                hash ^= bytes[i];
                hash *= Fnv1a64Prime;
            }

            return SyntheticIdFlag | hash;
        }

        /// <summary>
        /// Pure-C# parser for numeric SteamID64 values (with optional "Steam_" prefix),
        /// falling back to a deterministic synthetic 64-bit ID for non-numeric Crossplay/PlayFab IDs.
        /// </summary>
        public static bool TryParseSteamId64(string? rawPlatformId, out ulong steamId64)
        {
            steamId64 = 0UL;
            if (string.IsNullOrWhiteSpace(rawPlatformId))
            {
                return false;
            }

            string stripped = StripSteamPrefix(rawPlatformId);
            if (string.IsNullOrWhiteSpace(stripped))
            {
                return false;
            }

            if (ulong.TryParse(stripped, out ulong parsed) && parsed != 0UL)
            {
                steamId64 = parsed;
                return true;
            }

            steamId64 = ComputeSyntheticId(rawPlatformId!.Trim());
            return steamId64 != 0UL;
        }

        public static ulong ResolveFromPeerId(long senderPeerId)
        {
            return TryResolveFromPeerId(senderPeerId, out ulong steamId64) ? steamId64 : 0UL;
        }

        public static bool TryResolveFromPeerId(long senderPeerId, out ulong steamId64)
        {
            steamId64 = 0UL;

            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;
            if (znet == null || routedRpc == null)
            {
                return false;
            }

            // Listen-host local peer fallback ONLY on listen hosts (never dedicated/headless servers)
            // when senderPeerId == server peer ID.
            if (IsListenHost(znet) && senderPeerId == routedRpc.GetServerPeerID())
            {
                if (TryResolveLocalListenHostSteamId(znet, out steamId64))
                {
                    return true;
                }
            }

            ZNetPeer? peer = znet.GetPeer(senderPeerId);
            if (peer == null)
            {
                return false;
            }

            string? hostName = peer.m_socket?.GetHostName();
            if (!string.IsNullOrWhiteSpace(hostName))
            {
                string stripped = StripSteamPrefix(hostName);
                if (ulong.TryParse(stripped, out steamId64) && steamId64 != 0UL)
                {
                    return true;
                }

                // Non-numeric Crossplay/PlayFab socket host name: derive a consistent synthetic ID
                // directly from the immutable socket host name so the resolved peer ID never drifts
                // mid-session when m_characterID / znet.m_players populates or changes.
                if (TryParseSteamId64(hostName, out steamId64))
                {
                    return true;
                }
            }

            // Fallback only when the peer socket has no host name.
            if (peer.m_characterID != ZDOID.None && znet.m_players != null)
            {
                for (int i = 0; i < znet.m_players.Count; i++)
                {
                    ZNet.PlayerInfo info = znet.m_players[i];
                    if (info.m_characterID != peer.m_characterID)
                    {
                        continue;
                    }

                    if (info.m_userInfo.m_id.TryParseAsUInt64(out ulong parsed) && parsed != 0UL)
                    {
                        steamId64 = parsed;
                        return true;
                    }

                    if (info.m_userInfo.m_id.IsValid &&
                        TryParseSteamId64(info.m_userInfo.m_id.ToString(), out steamId64))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsListenHost(ZNet znet)
        {
            return znet != null && !znet.IsDedicated() && !Jotunn.Managers.GUIManager.IsHeadless();
        }

        private static bool TryResolveLocalListenHostSteamId(ZNet znet, out ulong steamId64)
        {
            steamId64 = 0UL;

            IUser? localUser = PlatformManager.DistributionPlatform?.LocalUser;
            if (localUser != null)
            {
                PlatformUserID platformId = localUser.PlatformUserID;
                if (platformId.IsValid && platformId.TryParseAsUInt64(out ulong parsed) && parsed != 0UL)
                {
                    steamId64 = parsed;
                    return true;
                }

                if (platformId.IsValid && TryParseSteamId64(platformId.ToString(), out steamId64))
                {
                    return true;
                }
            }

            if (znet.m_characterID != ZDOID.None && znet.m_players != null)
            {
                for (int i = 0; i < znet.m_players.Count; i++)
                {
                    ZNet.PlayerInfo info = znet.m_players[i];
                    if (info.m_characterID != znet.m_characterID)
                    {
                        continue;
                    }

                    if (info.m_userInfo.m_id.TryParseAsUInt64(out ulong parsed) && parsed != 0UL)
                    {
                        steamId64 = parsed;
                        return true;
                    }

                    if (info.m_userInfo.m_id.IsValid &&
                        TryParseSteamId64(info.m_userInfo.m_id.ToString(), out steamId64))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
