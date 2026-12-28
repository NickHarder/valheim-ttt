using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimTTT.Core;

namespace ValheimTTT.Arena
{
    public sealed class ZdoRoundCleaner
    {
        public static ZdoRoundCleaner Instance { get; } = new ZdoRoundCleaner();

        private static readonly int PlayerPrefabHash = "Player".GetStableHashCode();
        private static readonly int CorpsePrefabHash = "TTT_Corpse".GetStableHashCode();
        private static readonly int WoodDoorHash = "wood_door".GetStableHashCode();
        private static readonly int IronGateHash = "iron_gate".GetStableHashCode();
        private static readonly int DarkwoodGateHash = "darkwood_gate".GetStableHashCode();
        private static readonly int WoodGateHash = "wood_gate".GetStableHashCode();

        public int CleanupDynamicRoundZdos(float centerX, float elevationY, float centerZ, float radiusMeters = 260f)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return 0;
            if (ZDOMan.instance == null) return 0;

            float effectiveRadius = Math.Max(260f, radiusMeters);
            float radiusSq = effectiveRadius * effectiveRadius;
            float minY = elevationY - 120f;
            float maxY = elevationY + 300f;

            long sessionId = ZDOMan.GetSessionID();
            var protectedPlayerZdoIds = CollectActivePlayerZdoIds();
            var toDestroy = new List<ZDO>();
            var doorsToReset = new List<ZDO>();

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid()) continue;
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;

                // Protect active player avatars (4-way ZDOID check + Player prefab hash)
                if (protectedPlayerZdoIds.Contains(zdo.m_uid)) continue;
                int prefabHash = zdo.GetPrefab();
                if (prefabHash == PlayerPrefabHash) continue;

                Vector3 pos = zdo.GetPosition();
                float dx = pos.x - centerX;
                float dz = pos.z - centerZ;
                bool inHorizontalBounds = (dx * dx + dz * dz) <= radiusSq;
                bool inVerticalBounds = pos.y >= minY && pos.y <= maxY;

                // Protect static arena architecture, but reset Door ZDO states inside the arena on Prep
                if (zdo.GetBool(TttZdoKeys.ArenaPieceTag, false))
                {
                    if (inHorizontalBounds && inVerticalBounds && IsDoorZdo(zdo, prefabHash))
                    {
                        doorsToReset.Add(zdo);
                    }
                    continue;
                }

                if (inHorizontalBounds && inVerticalBounds)
                {
                    // Sweeps all non-player, non-arena-piece ZDOs inside [260m XZ, Y-120..Y+300]
                    // including untagged manually dropped ItemDrop ZDOs.
                    toDestroy.Add(zdo);
                }
                else
                {
                    bool isTaggedDynamic = zdo.GetInt(TttZdoKeys.RoundDynamicTag, 0) != 0 ||
                                           zdo.GetInt(TttZdoKeys.CorpseUid, 0) != 0 ||
                                           prefabHash == CorpsePrefabHash;

                    if (isTaggedDynamic && (inHorizontalBounds || pos.y >= 4800f))
                    {
                        // Sweep TTT_Corpse / ttt_round_dyn ZDOs even if they fell below 4800m within 260m XZ.
                        toDestroy.Add(zdo);
                    }
                    else if (inHorizontalBounds && pos.y >= 4800f && IsDroppedItemZdo(zdo))
                    {
                        // Sweep player-dropped items in the sky arena (Y >= 4800m) without ever touching ground-level survival items.
                        toDestroy.Add(zdo);
                    }
                }
            }

            // Reset all Door states inside the arena so every round begins with closed doors.
            for (int i = 0; i < doorsToReset.Count; i++)
            {
                ZDO doorZdo = doorsToReset[i];
                if (doorZdo == null || !doorZdo.IsValid()) continue;

                doorZdo.SetOwner(sessionId);
                doorZdo.Set("state", 0);

                if (ZNetScene.instance != null &&
                    ZNetScene.instance.m_instances.TryGetValue(doorZdo, out ZNetView doorView) &&
                    doorView != null)
                {
                    Door door = doorView.GetComponent<Door>();
                    if (door != null)
                    {
                        door.UpdateState();
                    }
                }
            }

            if (toDestroy.Count == 0) return 0;

            int removedCount = 0;

            for (int i = 0; i < toDestroy.Count; i++)
            {
                ZDO zdo = toDestroy[i];
                if (zdo == null || !zdo.IsValid()) continue;

                zdo.SetOwner(sessionId);

                if (ZNetScene.instance != null && ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view))
                {
                    ZNetScene.instance.m_instances.Remove(zdo);
                    if (view != null)
                    {
                        view.ResetZDO();
                        if (view.gameObject != null)
                        {
                            UnityEngine.Object.Destroy(view.gameObject);
                        }
                    }
                }

                ZDOMan.instance.DestroyZDO(zdo);
                removedCount++;
            }

            ZDOMan.instance.SendDestroyed();
            return removedCount;
        }

        private static bool IsDoorZdo(ZDO zdo, int prefabHash)
        {
            if (prefabHash == WoodDoorHash ||
                prefabHash == IronGateHash ||
                prefabHash == DarkwoodGateHash ||
                prefabHash == WoodGateHash)
            {
                return true;
            }

            if (ZNetScene.instance != null &&
                ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view) &&
                view != null &&
                view.GetComponent<Door>() != null)
            {
                return true;
            }

            return false;
        }

        private static bool IsDroppedItemZdo(ZDO zdo)
        {
            if (ZNetScene.instance != null &&
                ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view) &&
                view != null &&
                view.GetComponent<ItemDrop>() != null)
            {
                return true;
            }

            return zdo.GetInt(ZDOVars.s_itemStack, 0) > 0;
        }

        private static HashSet<ZDOID> CollectActivePlayerZdoIds()
        {
            var ids = new HashSet<ZDOID>();

            if (ZNet.instance != null)
            {
                if (!ZNet.instance.LocalPlayerCharacterID.IsNone())
                {
                    ids.Add(ZNet.instance.LocalPlayerCharacterID);
                }

                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer != null && !peer.m_characterID.IsNone())
                        {
                            ids.Add(peer.m_characterID);
                        }
                    }
                }

                List<ZDO> charZdos = ZNet.instance.GetAllCharacterZDOS();
                if (charZdos != null)
                {
                    for (int i = 0; i < charZdos.Count; i++)
                    {
                        ZDO cz = charZdos[i];
                        if (cz != null && cz.GetPrefab() == PlayerPrefabHash)
                        {
                            ids.Add(cz.m_uid);
                        }
                    }
                }
            }

            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p != null && p.m_nview != null && p.m_nview.IsValid())
                    {
                        ids.Add(p.m_nview.GetZDO().m_uid);
                    }
                }
            }

            return ids;
        }
    }
}
