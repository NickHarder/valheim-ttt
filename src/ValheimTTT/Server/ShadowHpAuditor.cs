using System;
using System.Collections.Generic;
using ValheimTTT.Core;

namespace ValheimTTT.Server
{
    public sealed class ShadowHpAuditor
    {
        private readonly Dictionary<ulong, PlayerSessionState> _sessions = new Dictionary<ulong, PlayerSessionState>();

        public void ResetAll(IEnumerable<PlayerSessionState> sessions)
        {
            _sessions.Clear();
            if (sessions == null)
            {
                return;
            }

            foreach (PlayerSessionState s in sessions)
            {
                s.ShadowHp = TttConstants.NormalizedMaxHp;
                s.ShadowArmor = 0f;
                _sessions[s.SteamId] = s;
            }
        }

        public void RegisterSession(PlayerSessionState session)
        {
            if (session == null)
            {
                return;
            }

            _sessions[session.SteamId] = session;
        }

        public bool ApplyAuthoritativeDamage(
            ulong victimSteamId,
            ulong attackerSteamId,
            float finalDamage,
            string weaponName,
            float killDistanceMeters,
            float posX,
            float posY,
            float posZ,
            out float remainingHp)
        {
            remainingHp = 0f;
            if (!_sessions.TryGetValue(victimSteamId, out PlayerSessionState? victim) || !victim.IsAlive)
            {
                return false;
            }

            float dmg = Math.Max(0f, finalDamage);
            victim.ShadowHp = Math.Max(0f, victim.ShadowHp - dmg);
            remainingHp = victim.ShadowHp;
            return remainingHp <= 0f;
        }
    }
}
