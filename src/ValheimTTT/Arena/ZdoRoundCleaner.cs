using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimTTT.Core;

namespace ValheimTTT.Arena
{
    public sealed class ZdoRoundCleaner
    {
        public static ZdoRoundCleaner Instance { get; } = new ZdoRoundCleaner();

        private const float SkyArenaAltitudeThresholdY = 5000f;

        private static class ValheimHashes
        {
            public static readonly int PlayerPrefabHash = "Player".GetStableHashCode();
            public static readonly int CorpsePrefabHash = "TTT_Corpse".GetStableHashCode();
            public static readonly int WoodDoorHash = "wood_door".GetStableHashCode();
            public static readonly int IronGateHash = "iron_gate".GetStableHashCode();
            public static readonly int DarkwoodGateHash = "darkwood_gate".GetStableHashCode();
            public static readonly int WoodGateHash = "wood_gate".GetStableHashCode();
            public static readonly HashSet<int> TttRoundItemPrefabHashes = BuildTttRoundItemPrefabHashes();

            private static HashSet<int> BuildTttRoundItemPrefabHashes()
            {
                var hashes = new HashSet<int>();
                string[] names =
                {
                    "BoltBone",
                    "ArrowWood",
                    TttWeaponIds.Crowbar,
                    TttWeaponIds.Arbalest,
                    TttWeaponIds.HuntsmanBow,
                    TttWeaponIds.DvergrRepeater,
                    TttWeaponIds.SkirmishSpear,
                    TttWeaponIds.ThrowingKnives,
                    TttWeaponIds.SmokeBomb,
                    TttWeaponIds.FireBomb,
                    TttWeaponIds.Blunderbuss,
                    TttWeaponIds.Battleaxe,
                    TttWeaponIds.Discombobulator,
                    TttWeaponIds.FrostCrossbow,
                    TttWeaponIds.DraugrClaws,
                    TttWeaponIds.MurderKnife,
                    TttWeaponIds.MurderCrossbow,
                    TttWeaponIds.InstagibCrossbow,
                    TttWeaponIds.RuneShard,
                    TttShopItemIds.AssassinDagger,
                    TttShopItemIds.SilencedBow,
                    TttShopItemIds.RunicC4,
                    TttShopItemIds.Disguiser,
                    TttShopItemIds.DnaScanner,
                    TttShopItemIds.HealingStation,
                    TttShopItemIds.Binoculars,
                    TttShopItemIds.Radar,
                    TttShopItemIds.FlareGun,
                    TttShopItemIds.Defuser,
                    TttShopItemIds.Decoy,
                    TttShopItemIds.Teleporter,
                    TttShopItemIds.MisfireCrossbow,
                    TttShopItemIds.CorpseBag,
                    TttShopItemIds.CorpseMine,
                    TttShopItemIds.Harpoon,
                    TttShopItemIds.GoldenCrossbow,
                    TttShopItemIds.FrostCrossbow,
                    TttShopItemIds.EclipseBlackout,
                    TttShopItemIds.WardStone,
                    TttShopItemIds.PoisonedMead,
                    TttShopItemIds.OdinRavenHorn,
                    TttShopItemIds.PocketPortal,
                    TttShopItemIds.TarFlask,
                    TttShopItemIds.FramingVial
                };

                for (int i = 0; i < names.Length; i++)
                {
                    hashes.Add(names[i].GetStableHashCode());
                }

                return hashes;
            }
        }

        public static bool IsTttRoundItemPrefabHash(int prefabHash)
        {
            return ValheimHashes.TttRoundItemPrefabHashes.Contains(prefabHash);
        }

        /// <summary>
        /// Pure-C# round-cleanup decision predicate (directly testable under net8.0).
        /// CRITICAL: When elevationY &lt; 5000f (Grounded / Ocean / OpenWorld), NEVER destroys untagged world
        /// trees, rocks, dungeons, or player bases — ONLY sweeps ZDOs carrying TttZdoKeys dynamic/corpse tags
        /// or TTT round ItemDrops inside the arena bounds.
        /// </summary>
        public static bool ShouldDestroyZdoInRoundCleanup(
            float elevationY,
            bool isProtectedPlayer,
            bool isArenaPiece,
            bool hasRoundDynamicTag,
            bool hasCorpseTagOrPrefab,
            bool isDroppedItem,
            bool isTttRoundItemPrefab,
            bool inHorizontalBounds,
            bool inVerticalBounds,
            float zdoY)
        {
            if (isProtectedPlayer || isArenaPiece)
            {
                return false;
            }

            bool isTaggedDynamic = hasRoundDynamicTag || hasCorpseTagOrPrefab;

            if (elevationY < SkyArenaAltitudeThresholdY)
            {
                if (isTaggedDynamic && inHorizontalBounds)
                {
                    return true;
                }

                if (isDroppedItem && isTttRoundItemPrefab && inHorizontalBounds && inVerticalBounds)
                {
                    return true;
                }

                return false;
            }

            // Legacy SkyPlatform altitude (>= 5000m)
            if (inHorizontalBounds && inVerticalBounds)
            {
                return true;
            }

            if (isTaggedDynamic && (inHorizontalBounds || zdoY >= 4800f))
            {
                return true;
            }

            if (inHorizontalBounds && zdoY >= 4800f && isDroppedItem)
            {
                return true;
            }

            return false;
        }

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
                if (prefabHash == ValheimHashes.PlayerPrefabHash) continue;

                Vector3 pos = zdo.GetPosition();
                float dx = pos.x - centerX;
                float dz = pos.z - centerZ;
                bool inHorizontalBounds = (dx * dx + dz * dz) <= radiusSq;
                bool inVerticalBounds = pos.y >= minY && pos.y <= maxY;

                // Protect static arena architecture, but reset Door ZDO states inside the arena on Prep
                bool isArenaPiece = zdo.GetBool(TttZdoKeys.ArenaPieceTag, false);
                if (isArenaPiece)
                {
                    if (inHorizontalBounds && inVerticalBounds && IsDoorZdo(zdo, prefabHash))
                    {
                        doorsToReset.Add(zdo);
                    }
                    continue;
                }

                bool hasRoundDynamicTag = zdo.GetInt(TttZdoKeys.RoundDynamicTag, 0) != 0;
                bool hasCorpseTagOrPrefab = zdo.GetInt(TttZdoKeys.CorpseUid, 0) != 0 || prefabHash == ValheimHashes.CorpsePrefabHash;
                bool isDroppedItem = IsDroppedItemZdo(zdo);
                bool isTttRoundItemPrefab = IsTttRoundItemPrefabHash(prefabHash);

                if (ShouldDestroyZdoInRoundCleanup(
                        elevationY,
                        isProtectedPlayer: false,
                        isArenaPiece: false,
                        hasRoundDynamicTag: hasRoundDynamicTag,
                        hasCorpseTagOrPrefab: hasCorpseTagOrPrefab,
                        isDroppedItem: isDroppedItem,
                        isTttRoundItemPrefab: isTttRoundItemPrefab,
                        inHorizontalBounds: inHorizontalBounds,
                        inVerticalBounds: inVerticalBounds,
                        zdoY: pos.y))
                {
                    toDestroy.Add(zdo);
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

                if (ZNetScene.instance != null &&
                    ZNetScene.instance.m_instances != null &&
                    ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view))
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
            if (prefabHash == ValheimHashes.WoodDoorHash ||
                prefabHash == ValheimHashes.IronGateHash ||
                prefabHash == ValheimHashes.DarkwoodGateHash ||
                prefabHash == ValheimHashes.WoodGateHash)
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
                        if (cz != null && cz.GetPrefab() == ValheimHashes.PlayerPrefabHash)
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
