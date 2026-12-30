using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.UI;

namespace ValheimTTT.Audio
{
    /// <summary>
    /// Client-side dynamic Valheim 1.0 audio atmosphere controller for ValheimTTT:
    /// suppresses high-altitude sky wind roar via <see cref="AudioMan.SetIndoor"/>
    /// inside the sky arena (Y >= 5400m) and triggers authentic vanilla
    /// <see cref="MusicMan"/> combat tension stingers during Sudden Death, Final 30s,
    /// Fenrir Eclipse, and Ashlands Cinder Storm.
    /// </summary>
    public static class TttMusicController
    {
        private const float SkyArenaWindSuppressMinY = 5400f;
        private const float FinalClimaxThresholdSec = 30f;
        private const float CombatMusicRefreshIntervalSec = 6.0f;
        private const string CombatTrackKey = "combat";

        private static bool _eventsWired;
        private static bool _indoorOverrideActive;
        private static bool _priorIndoorState;
        private static bool _isInternalAudioCall;
        private static bool _combatMusicActive;
        private static float _combatRefreshAccum;

        private static bool _sabotageEclipseActive;
        private static float _sabotageEclipseEndTime;
        private static bool _sabotageCinderStormActive;
        private static float _sabotageCinderStormEndTime;

        public static bool IsIndoorOverrideActive => _indoorOverrideActive;
        public static bool IsCombatMusicActive => _combatMusicActive;

        public static bool ShouldSuppressSkyWind(float playerY)
        {
            return playerY >= SkyArenaWindSuppressMinY;
        }

        /// <summary>
        /// Pure decision helper determining whether combat tension music should be active
        /// for the given round state and sabotage flags.
        /// </summary>
        public static bool ShouldPlayCombatMusic(
            RoundPhase phase,
            int roundId,
            float remainingSeconds,
            bool isHaste,
            TttGameMode activeMode,
            bool isEclipseActive,
            bool isCinderStormActive)
        {
            if (phase != RoundPhase.Active)
            {
                return false;
            }

            if (isEclipseActive || isCinderStormActive)
            {
                return true;
            }

            bool isSuddenDeath = (isHaste && remainingSeconds <= 0.01f && roundId > 0) ||
                                 activeMode == TttGameMode.Duel;
            if (isSuddenDeath)
            {
                return true;
            }

            bool isFinal30s = remainingSeconds > 0f && remainingSeconds <= FinalClimaxThresholdSec;
            return isFinal30s;
        }

        public static void UpdateMusic(float dt)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            EnsureEventsWired();

            if (!TttSessionGate.IsActiveSession || !TttBalanceConfig.Current.MusicStingersEnabled)
            {
                if (_indoorOverrideActive || _combatMusicActive)
                {
                    Reset();
                }

                return;
            }

            // 1. Suppress high-altitude sky wind roar ONLY while player is at sky altitude (Y >= 5400m).
            Player? local = Player.m_localPlayer;
            bool inSkyArena;
            if (local != null)
            {
                inSkyArena = ShouldSuppressSkyWind(local.transform.position.y);
            }
            else
            {
                inSkyArena = SkyArenaManager.Instance.IsArenaLoaded &&
                             ShouldSuppressSkyWind(SkyArenaManager.Instance.GetArenaCenter().y);
            }

            if (inSkyArena)
            {
                ApplyIndoorWindSuppression(true);
            }
            else if (_indoorOverrideActive)
            {
                ApplyIndoorWindSuppression(false);
            }

            // 2. Drive MusicMan "combat" track during Sudden Death / Final 30s / Fenrir Eclipse / Cinder Storm.
            RoundStatePacket roundState = TttHudOverlay.CurrentRoundState;
            float now = Time.unscaledTime;
            bool eclipseActive = ShopTransactionService.IsLocalEclipseActive ||
                                 (_sabotageEclipseActive && now <= _sabotageEclipseEndTime);
            bool cinderStormActive = _sabotageCinderStormActive && now <= _sabotageCinderStormEndTime;

            bool shouldPlayCombat = ShouldPlayCombatMusic(
                roundState.Phase,
                roundState.RoundId,
                roundState.RemainingSeconds,
                roundState.IsHaste,
                roundState.ActiveMode,
                eclipseActive,
                cinderStormActive);

            if (shouldPlayCombat)
            {
                MusicMan? music = MusicMan.instance;
                if (music != null)
                {
                    if (!_combatMusicActive)
                    {
                        _combatMusicActive = true;
                        _combatRefreshAccum = 0f;
                        music.LocationMusic(CombatTrackKey);
                        music.TriggerMusic(CombatTrackKey);
                        music.ResetCombatTimer();
                    }
                    else
                    {
                        _combatRefreshAccum += dt > 0f ? dt : 0f;
                        if (_combatRefreshAccum >= CombatMusicRefreshIntervalSec)
                        {
                            _combatRefreshAccum = 0f;
                            music.ResetCombatTimer();
                            music.TriggerMusic(CombatTrackKey);
                        }
                    }
                }
            }
            else if (_combatMusicActive &&
                     (roundState.Phase == RoundPhase.Post ||
                      roundState.Phase == RoundPhase.Wait ||
                      roundState.Phase == RoundPhase.Prep ||
                      (!eclipseActive && !cinderStormActive)))
            {
                ClearCombatMusic();
            }
        }

        public static void Reset()
        {
            _sabotageEclipseActive = false;
            _sabotageEclipseEndTime = 0f;
            _sabotageCinderStormActive = false;
            _sabotageCinderStormEndTime = 0f;

            if (GUIManager.IsHeadless())
            {
                _indoorOverrideActive = false;
                _priorIndoorState = false;
                _combatMusicActive = false;
                _combatRefreshAccum = 0f;
                return;
            }

            if (_indoorOverrideActive)
            {
                ApplyIndoorWindSuppression(false);
            }

            if (_combatMusicActive)
            {
                ClearCombatMusic();
            }
        }

        private static void EnsureEventsWired()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnSabotageSyncReceived -= HandleSabotageSync;
            UnicastRpcBus.OnSabotageSyncReceived += HandleSabotageSync;
            UnicastRpcBus.OnRoundStateReceived -= HandleRoundStateReceived;
            UnicastRpcBus.OnRoundStateReceived += HandleRoundStateReceived;
        }

        private static void HandleSabotageSync(SabotageSyncPacket pkt)
        {
            if (pkt == null)
            {
                _sabotageEclipseActive = false;
                _sabotageEclipseEndTime = 0f;
                _sabotageCinderStormActive = false;
                _sabotageCinderStormEndTime = 0f;
                return;
            }

            float now = Time.unscaledTime;
            if (pkt.EclipseActive && pkt.RemainingSeconds > 0.01f)
            {
                _sabotageEclipseActive = true;
                _sabotageEclipseEndTime = now + pkt.RemainingSeconds;
            }
            else
            {
                _sabotageEclipseActive = false;
                _sabotageEclipseEndTime = 0f;
            }

            if (pkt.CinderStormActive && pkt.CinderStormRemainingSeconds > 0.01f)
            {
                _sabotageCinderStormActive = true;
                _sabotageCinderStormEndTime = now + pkt.CinderStormRemainingSeconds;
            }
            else
            {
                _sabotageCinderStormActive = false;
                _sabotageCinderStormEndTime = 0f;
            }
        }

        private static void HandleRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            if (pkt.Phase == RoundPhase.Post || pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep)
            {
                _sabotageEclipseActive = false;
                _sabotageEclipseEndTime = 0f;
                _sabotageCinderStormActive = false;
                _sabotageCinderStormEndTime = 0f;

                if (_combatMusicActive)
                {
                    ClearCombatMusic();
                }
            }
        }

        private static void ApplyIndoorWindSuppression(bool suppress)
        {
            AudioMan? audio = AudioMan.instance;

            if (suppress)
            {
                if (!_indoorOverrideActive && audio != null)
                {
                    _priorIndoorState = audio.m_indoor;
                }

                _indoorOverrideActive = true;
                if (audio == null || audio.m_indoor)
                {
                    return;
                }

                _isInternalAudioCall = true;
                try
                {
                    audio.SetIndoor(true);
                }
                finally
                {
                    _isInternalAudioCall = false;
                }

                return;
            }

            bool restoreIndoor = _priorIndoorState;
            _indoorOverrideActive = false;
            _priorIndoorState = false;

            if (audio == null)
            {
                return;
            }

            _isInternalAudioCall = true;
            try
            {
                audio.SetIndoor(restoreIndoor);
            }
            finally
            {
                _isInternalAudioCall = false;
            }
        }

        private static void ClearCombatMusic()
        {
            _combatMusicActive = false;
            _combatRefreshAccum = 0f;

            MusicMan? music = MusicMan.instance;
            if (music == null)
            {
                return;
            }

            music.LocationMusic(string.Empty);
            music.Reset();
        }

#pragma warning disable Harmony003
        [HarmonyPatch(typeof(AudioMan), nameof(AudioMan.SetIndoor), new[] { typeof(bool) })]
        private static class AudioManSetIndoorPatch
        {
            private static void Prefix([HarmonyArgument(0)] ref bool indoor)
            {
                if (!_isInternalAudioCall && _indoorOverrideActive && !indoor)
                {
                    indoor = true;
                }
            }
        }
#pragma warning restore Harmony003
    }
}
