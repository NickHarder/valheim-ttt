using System.Collections.Generic;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Core;
using ValheimTTT.Network;

namespace ValheimTTT.Death
{
    /// <summary>
    /// Registers and spawns persistent TTT_Corpse prefabs cloned from Player_ragdoll.
    /// Strips the vanilla Ragdoll component immediately so m_ttl = 8f cannot despawn corpses.
    /// Writes ONLY public ZDO appearance fields and public TttZdoKeys (zero secrets).
    /// </summary>
    public static class TttCorpsePrefab
    {
        public const string PrefabName = "TTT_Corpse";

        private static readonly int CorpsePrefabHash = PrefabName.GetStableHashCode();
        private static readonly Dictionary<int, ZDOID> CorpseZdoIds = new Dictionary<int, ZDOID>();
        private static bool _clientEventsWired;
        private static int _lastBurnEffectCorpseUid;
        private static float _lastBurnEffectTime = -10f;

        public static void ClearCorpseCache()
        {
            CorpseZdoIds.Clear();
        }

        public static void WireClientEvents()
        {
            if (_clientEventsWired)
            {
                return;
            }

            _clientEventsWired = true;
            UnicastRpcBus.OnCorpseBurnedReceived += PlayClientCorpseBurnEffect;
        }

        public static void Register()
        {
            if (PrefabManager.Instance == null)
            {
                return;
            }

            if (PrefabManager.Instance.GetPrefab(PrefabName) != null)
            {
                return;
            }

            GameObject? cloned = PrefabManager.Instance.CreateClonedPrefab(PrefabName, "Player_ragdoll");
            if (cloned == null)
            {
                Jotunn.Logger.LogWarning("[ValheimTTT] Failed to clone Player_ragdoll for TTT_Corpse.");
                return;
            }

            // CRITICAL: Strip every vanilla Ragdoll component immediately so its hardcoded
            // m_ttl = 8f despawn timer cannot destroy the corpse mid-round.
            Ragdoll[] ragdolls = cloned.GetComponentsInChildren<Ragdoll>(includeInactive: true);
            for (int i = 0; i < ragdolls.Length; i++)
            {
                if (ragdolls[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(ragdolls[i]);
                }
            }

            // CRITICAL: m_persistent = true prevents Valheim from deleting corpses mid-round
            // when all peers temporarily leave the corpse's zone ownership area.
            ZNetView nview = cloned.GetComponent<ZNetView>() ?? cloned.AddComponent<ZNetView>();
            nview.m_persistent = true;
            nview.m_distant = false;

            if (cloned.GetComponent<TttCorpseComponent>() == null)
            {
                cloned.AddComponent<TttCorpseComponent>();
            }

            if (PrefabManager.Instance.GetPrefab(PrefabName) == null)
            {
                PrefabManager.Instance.AddPrefab(new CustomPrefab(cloned, false));
            }
        }

        public static GameObject? SpawnCorpseForMetadata(CorpseMetadata meta, long victimPeerId, int roundId)
        {
            if (meta == null)
            {
                return null;
            }

            ZDO? victimZdo = ResolveVictimZdo(victimPeerId, meta.VictimName);

            GameObject? prefab = ZNetScene.instance != null
                ? ZNetScene.instance.GetPrefab(PrefabName)
                : null;
            if (prefab == null && PrefabManager.Instance != null)
            {
                prefab = PrefabManager.Instance.GetPrefab(PrefabName);
            }

            if (prefab == null)
            {
                Jotunn.Logger.LogWarning("[ValheimTTT] TTT_Corpse prefab is not registered; cannot spawn corpse.");
                return null;
            }

            Vector3 spawnPos = new Vector3(meta.PosX, meta.PosY, meta.PosZ);
            GameObject corpse = UnityEngine.Object.Instantiate(prefab, spawnPos, Quaternion.identity);

            ZNetView? corpseView = corpse.GetComponent<ZNetView>();
            ZDO? corpseZdo = corpseView != null && corpseView.IsValid() ? corpseView.GetZDO() : null;
            if (corpseZdo != null)
            {
                if (victimZdo != null)
                {
                    corpseZdo.Set(ZDOVars.s_skinColor, victimZdo.GetVec3(ZDOVars.s_skinColor, Vector3.one));
                    corpseZdo.Set(ZDOVars.s_hairColor, victimZdo.GetVec3(ZDOVars.s_hairColor, Vector3.one));
                    corpseZdo.Set(ZDOVars.s_modelIndex, victimZdo.GetInt(ZDOVars.s_modelIndex, 0));
                    corpseZdo.Set(ZDOVars.s_beardItem, victimZdo.GetInt(ZDOVars.s_beardItem, 0));
                    corpseZdo.Set(ZDOVars.s_hairItem, victimZdo.GetInt(ZDOVars.s_hairItem, 0));
                    corpseZdo.Set(ZDOVars.s_chestItem, victimZdo.GetInt(ZDOVars.s_chestItem, 0));
                    corpseZdo.Set(ZDOVars.s_legItem, victimZdo.GetInt(ZDOVars.s_legItem, 0));
                    corpseZdo.Set(ZDOVars.s_helmetItem, victimZdo.GetInt(ZDOVars.s_helmetItem, 0));
                    corpseZdo.Set(ZDOVars.s_shoulderItem, victimZdo.GetInt(ZDOVars.s_shoulderItem, 0));
                }

                // Write ONLY public-plane keys. Never write roles, killer IDs, or unconfirmed death data.
                corpseZdo.Set(TttZdoKeys.CorpseUid, meta.CorpseUid);
                corpseZdo.Set(TttZdoKeys.CorpseConfirmed, false);
                corpseZdo.Set(TttZdoKeys.RoundDynamicTag, roundId);

                if (meta.CorpseUid > 0)
                {
                    CorpseZdoIds[meta.CorpseUid] = corpseZdo.m_uid;
                }
            }

            VisEquipment? visEq = corpse.GetComponent<VisEquipment>();
            if (visEq != null)
            {
                visEq.UpdateVisuals();
            }

            TttCorpseComponent? component = corpse.GetComponent<TttCorpseComponent>();
            if (component != null)
            {
                component.Initialize(meta.CorpseUid);
            }

            return corpse;
        }

        public static void MoveCorpseZdo(int corpseUid, float x, float y, float z)
        {
            if (corpseUid <= 0
                || ZNet.instance == null
                || !ZNet.instance.IsServer()
                || ZDOMan.instance == null)
            {
                return;
            }

            if (float.IsNaN(x) || float.IsInfinity(x)
                || float.IsNaN(y) || float.IsInfinity(y)
                || float.IsNaN(z) || float.IsInfinity(z))
            {
                return;
            }

            ZDO? zdo = FindCorpseZdo(corpseUid);
            if (zdo == null || !zdo.IsValid())
            {
                return;
            }

            long sessionId = ZDOMan.GetSessionID();
            Vector3 targetPos = new Vector3(x, y, z);

            zdo.SetOwner(sessionId);
            zdo.SetPosition(targetPos);
            zdo.IncreaseDataRevision();

            if (ZNetScene.instance != null && ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view) && view != null)
            {
                TttCorpseComponent? corpseComp = view.GetComponent<TttCorpseComponent>();
                if (corpseComp != null)
                {
                    corpseComp.SnapRootPosition(targetPos);
                }
                else
                {
                    view.transform.position = targetPos;
                }
            }
        }

        public static void DestroyCorpseZdo(int corpseUid)
        {
            if (corpseUid <= 0
                || ZNet.instance == null
                || !ZNet.instance.IsServer()
                || ZDOMan.instance == null)
            {
                return;
            }

            ZDO? zdo = FindCorpseZdo(corpseUid);
            CorpseZdoIds.Remove(corpseUid);
            if (zdo == null || !zdo.IsValid())
            {
                return;
            }

            long sessionId = ZDOMan.GetSessionID();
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
            ZDOMan.instance.SendDestroyed();
        }

        public static void PlayClientCorpseBurnEffect(int corpseUid)
        {
            if (corpseUid <= 0 || GUIManager.IsHeadless())
            {
                return;
            }

            if (_lastBurnEffectCorpseUid == corpseUid && Time.realtimeSinceStartup - _lastBurnEffectTime < 0.5f)
            {
                return;
            }

            Vector3 effectPos;
            TttCorpseComponent? corpse = TttCorpseComponent.FindByCorpseUid(corpseUid);
            if (corpse != null)
            {
                effectPos = corpse.transform.position;
            }
            else
            {
                ZDO? zdo = FindCorpseZdo(corpseUid);
                if (zdo == null || !zdo.IsValid())
                {
                    return;
                }

                effectPos = zdo.GetPosition();
            }

            _lastBurnEffectCorpseUid = corpseUid;
            _lastBurnEffectTime = Time.realtimeSinceStartup;

            var burnGo = new GameObject("TTT_CorpseBurnEffect");
            burnGo.transform.position = effectPos + Vector3.up * 0.35f;

            // Orange ember burst
            var embers = burnGo.AddComponent<ParticleSystem>();
            var emberMain = embers.main;
            emberMain.duration = 1.6f;
            emberMain.loop = false;
            emberMain.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            emberMain.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.4f);
            emberMain.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.45f);
            emberMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.52f, 0.12f, 0.95f),
                new Color(1.0f, 0.28f, 0.05f, 0.85f));
            emberMain.gravityModifier = -0.18f;
            emberMain.maxParticles = 90;

            var emberEmission = embers.emission;
            emberEmission.enabled = true;
            emberEmission.rateOverTime = 42f;

            var emberShape = embers.shape;
            emberShape.enabled = true;
            emberShape.shapeType = ParticleSystemShapeType.Sphere;
            emberShape.radius = 0.65f;

            // Dark rising smoke fade
            var smokeGo = new GameObject("Smoke");
            smokeGo.transform.SetParent(burnGo.transform, false);
            var smoke = smokeGo.AddComponent<ParticleSystem>();
            var smokeMain = smoke.main;
            smokeMain.duration = 1.8f;
            smokeMain.loop = false;
            smokeMain.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.0f);
            smokeMain.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.95f);
            smokeMain.startSize = new ParticleSystem.MinMaxCurve(0.9f, 1.8f);
            smokeMain.startColor = new ParticleSystem.MinMaxGradient(new Color(0.22f, 0.20f, 0.19f, 0.65f));
            smokeMain.gravityModifier = -0.08f;
            smokeMain.maxParticles = 48;

            var smokeEmission = smoke.emission;
            smokeEmission.enabled = true;
            smokeEmission.rateOverTime = 20f;

            var smokeShape = smoke.shape;
            smokeShape.enabled = true;
            smokeShape.shapeType = ParticleSystemShapeType.Sphere;
            smokeShape.radius = 0.55f;

            var glow = burnGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1.0f, 0.48f, 0.14f, 1f);
            glow.range = 6.0f;
            glow.intensity = 2.6f;

            embers.Play();
            smoke.Play();
            UnityEngine.Object.Destroy(burnGo, 3.2f);
        }

        private static ZDO? FindCorpseZdo(int corpseUid)
        {
            if (ZDOMan.instance == null || corpseUid <= 0)
            {
                return null;
            }

            if (CorpseZdoIds.TryGetValue(corpseUid, out ZDOID cachedId))
            {
                ZDO? cachedZdo = ZDOMan.instance.GetZDO(cachedId);
                if (cachedZdo != null
                    && cachedZdo.IsValid()
                    && cachedZdo.GetPrefab() == CorpsePrefabHash
                    && cachedZdo.GetInt(TttZdoKeys.CorpseUid, 0) == corpseUid)
                {
                    return cachedZdo;
                }

                CorpseZdoIds.Remove(corpseUid);
            }

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid())
                {
                    continue;
                }

                if (zdo.GetPrefab() != CorpsePrefabHash)
                {
                    continue;
                }

                if (zdo.GetInt(TttZdoKeys.CorpseUid, 0) == corpseUid)
                {
                    CorpseZdoIds[corpseUid] = zdo.m_uid;
                    return zdo;
                }
            }

            return null;
        }

        private static ZDO? ResolveVictimZdo(long victimPeerId, string victimName)
        {
            if (ZNet.instance != null && ZDOMan.instance != null)
            {
                ZNetPeer? peer = ZNet.instance.GetPeer(victimPeerId);
                if (peer != null && !peer.m_characterID.IsNone())
                {
                    ZDO? peerZdo = ZDOMan.instance.GetZDO(peer.m_characterID);
                    if (peerZdo != null)
                    {
                        return peerZdo;
                    }
                }

                foreach (Player player in Player.GetAllPlayers())
                {
                    if (player == null)
                    {
                        continue;
                    }

                    bool matchById = peer != null && !peer.m_characterID.IsNone() && player.GetZDOID() == peer.m_characterID;
                    bool matchByName = !string.IsNullOrEmpty(victimName) && player.GetPlayerName() == victimName;
                    if (matchById || matchByName)
                    {
                        ZNetView? pView = player.GetComponent<ZNetView>();
                        if (pView != null && pView.IsValid())
                        {
                            return pView.GetZDO();
                        }
                    }
                }
            }

            return null;
        }
    }
}
