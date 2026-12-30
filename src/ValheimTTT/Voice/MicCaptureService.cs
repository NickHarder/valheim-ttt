using System;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;

namespace ValheimTTT.Voice
{
    public sealed class MicCaptureService : MonoBehaviour
    {
        private const int ClipLengthSeconds = 1;
        private const int MaxOpusFrameBytes = 512;

        public event Action<VoiceChannel, byte[], int, bool>? OnEncodedFrame;

        public VoiceChannel ActiveSendChannel { get; private set; } = VoiceChannel.Proximity;
        public bool IsTransmitting { get; private set; }
        public string? SelectedDeviceName { get; set; }

        public bool HasMicrophoneDevice => Microphone.devices != null && Microphone.devices.Length > 0;

        public string MicStatus => !HasMicrophoneDevice
            ? "NO MIC"
            : (_codec == null || !_codec.IsAvailable
                ? "NO CODEC"
                : (IsTransmitting ? "TRANSMITTING" : "READY"));

        private OpusCodecWrapper? _codec;
        private AudioClip? _micClip;
        private string? _activeDevice;
        private int _lastReadPos;
        private int _frameFill;
        private bool _wasTransmitting;
        private VoiceChannel _lastTxChannel = VoiceChannel.Proximity;
        private double _micResamplePos;
        private float _micPrevSample;
        private bool _hasMicPrevSample;

        private float[] _captureScratch = new float[TttConstants.VoiceSampleRate];
        private readonly short[] _framePcm = new short[TttConstants.VoiceFrameSamples];
        private readonly byte[] _opusOut = new byte[MaxOpusFrameBytes];

        private void Awake()
        {
            try
            {
                _codec = new OpusCodecWrapper();
            }
            catch (Exception ex)
            {
                _codec = null;
                Jotunn.Logger.LogWarning($"[ValheimTTT] Voice mic capture codec init failed ({ex.Message}); mic encoding disabled.");
            }
        }

        private void OnEnable()
        {
            TttSessionGate.OnSessionActivationChanged -= HandleSessionActivationChanged;
            TttSessionGate.OnSessionActivationChanged += HandleSessionActivationChanged;

            if (TttSessionGate.IsActiveSession)
            {
                StartCapture();
            }
            else
            {
                StopCapture();
            }
        }

        private void OnDisable()
        {
            TttSessionGate.OnSessionActivationChanged -= HandleSessionActivationChanged;
            FinishTransmissionIfNeeded();
            StopCapture();
            IsTransmitting = false;
            _wasTransmitting = false;
        }

        private void OnDestroy()
        {
            TttSessionGate.OnSessionActivationChanged -= HandleSessionActivationChanged;
            StopCapture();
            _codec?.Dispose();
            _codec = null;
        }

        private void HandleSessionActivationChanged(bool active)
        {
            if (!active)
            {
                FinishTransmissionIfNeeded();
                StopCapture();
                IsTransmitting = false;
                _wasTransmitting = false;
                return;
            }

            if (isActiveAndEnabled)
            {
                StartCapture();
            }
        }

        public void StartCapture()
        {
            if (!TttSessionGate.IsActiveSession)
            {
                StopCapture();
                return;
            }

            if (!HasMicrophoneDevice)
            {
                _micClip = null;
                _activeDevice = null;
                return;
            }

            string? chosen = null;
            if (!string.IsNullOrEmpty(SelectedDeviceName))
            {
                for (int i = 0; i < Microphone.devices.Length; i++)
                {
                    if (string.Equals(Microphone.devices[i], SelectedDeviceName, StringComparison.Ordinal))
                    {
                        chosen = SelectedDeviceName;
                        break;
                    }
                }
            }

            chosen ??= Microphone.devices[0];
            if (_micClip != null && string.Equals(_activeDevice, chosen, StringComparison.Ordinal) && Microphone.IsRecording(_activeDevice))
            {
                return;
            }

            StopCapture();
            _activeDevice = chosen;
            _micClip = Microphone.Start(_activeDevice, true, ClipLengthSeconds, TttConstants.VoiceSampleRate);
            _lastReadPos = 0;
            _frameFill = 0;
            _micResamplePos = 0.0;
            _micPrevSample = 0f;
            _hasMicPrevSample = false;
        }

        public void StopCapture()
        {
            if (!string.IsNullOrEmpty(_activeDevice))
            {
                try
                {
                    Microphone.End(_activeDevice);
                }
                catch
                {
                    // Safe if audio backend is already torn down.
                }
            }

            _activeDevice = null;

            if (_micClip != null)
            {
                Destroy(_micClip);
                _micClip = null;
            }

            _lastReadPos = 0;
            _frameFill = 0;
            _micResamplePos = 0.0;
            _micPrevSample = 0f;
            _hasMicPrevSample = false;
        }

        private void Update()
        {
            var cfg = TttConfig.Instance;
            if (!TttSessionGate.IsActiveSession)
            {
                FinishTransmissionIfNeeded();
                if (_micClip != null || !string.IsNullOrEmpty(_activeDevice))
                {
                    StopCapture();
                }
                return;
            }

            if (_codec == null || !_codec.IsAvailable || _micClip == null || string.IsNullOrEmpty(_activeDevice) || !Microphone.IsRecording(_activeDevice))
            {
                FinishTransmissionIfNeeded();
                return;
            }

            int writePos = Microphone.GetPosition(_activeDevice);
            bool uiBlocked = IsTextInputOrMenuFocused();
            if (uiBlocked)
            {
                if (writePos >= 0)
                {
                    _lastReadPos = writePos;
                }
                _frameFill = 0;
                _micResamplePos = 0.0;
                _micPrevSample = 0f;
                _hasMicPrevSample = false;
                FinishTransmissionIfNeeded();
                return;
            }

            if (writePos < 0 || writePos == _lastReadPos)
            {
                if (!IsPttHeld(cfg, out _, out _) && !(cfg?.UseVoiceActivityDetection.Value ?? false))
                {
                    FinishTransmissionIfNeeded();
                }
                return;
            }

            int clipSamples = _micClip.samples;
            if (clipSamples <= 0)
            {
                return;
            }

            int ch = Math.Max(1, _micClip.channels);
            int srcRate = Math.Max(8000, _micClip.frequency);

            int delta = writePos - _lastReadPos;
            if (delta < 0)
            {
                delta += clipSamples;
            }

            if (delta <= 0)
            {
                return;
            }

            if (delta > clipSamples)
            {
                delta = clipSamples;
            }

            int requiredScratch = clipSamples * ch;
            if (_captureScratch.Length < requiredScratch)
            {
                _captureScratch = new float[requiredScratch];
            }

            int firstChunk = Math.Min(delta, clipSamples - _lastReadPos);
            _micClip.GetData(new Span<float>(_captureScratch, 0, firstChunk * ch), _lastReadPos);

            if (firstChunk < delta)
            {
                int secondChunk = delta - firstChunk;
                _micClip.GetData(new Span<float>(_captureScratch, firstChunk * ch, secondChunk * ch), 0);
            }

            _lastReadPos = (_lastReadPos + delta) % clipSamples;

            // Downmix multi-channel microphones to mono in-place (zero extra allocation).
            if (ch > 1)
            {
                float invCh = 1f / ch;
                for (int f = 0; f < delta; f++)
                {
                    float sum = 0f;
                    int baseIdx = f * ch;
                    for (int c = 0; c < ch; c++)
                    {
                        sum += _captureScratch[baseIdx + c];
                    }
                    _captureScratch[f] = sum * invCh;
                }
            }

            bool pttAny = IsPttHeld(cfg, out bool proxHeld, out bool radioHeld);
            bool vadEnabled = cfg?.UseVoiceActivityDetection.Value ?? false;
            float vadThreshold = cfg?.VadThreshold.Value ?? 0.02f;

            ActiveSendChannel = ResolveSendChannel(proxHeld, radioHeld);

            if (srcRate == TttConstants.VoiceSampleRate)
            {
                for (int i = 0; i < delta; i++)
                {
                    PushMonoSample48k(_captureScratch[i], pttAny, vadEnabled, vadThreshold);
                }
            }
            else
            {
                double step = (double)srcRate / TttConstants.VoiceSampleRate;
                if (!_hasMicPrevSample)
                {
                    _micPrevSample = _captureScratch[0];
                    _hasMicPrevSample = true;
                    _micResamplePos = 1.0;
                }

                double pos = _micResamplePos;
                while (pos < delta)
                {
                    int idx = (int)pos;
                    float s0 = idx == 0 ? _micPrevSample : _captureScratch[idx - 1];
                    float s1 = _captureScratch[idx];
                    float frac = (float)(pos - idx);
                    float resampled = s0 + ((s1 - s0) * frac);

                    PushMonoSample48k(resampled, pttAny, vadEnabled, vadThreshold);
                    pos += step;
                }

                _micResamplePos = pos - delta;
                _micPrevSample = _captureScratch[delta - 1];
            }
        }

        private void PushMonoSample48k(float sample, bool pttAny, bool vadEnabled, float vadThreshold)
        {
            if (sample > 1f) sample = 1f;
            else if (sample < -1f) sample = -1f;

            _framePcm[_frameFill++] = (short)(sample * 32767f);
            if (_frameFill < TttConstants.VoiceFrameSamples)
            {
                return;
            }

            bool shouldTransmit = pttAny;
            if (!shouldTransmit && vadEnabled)
            {
                shouldTransmit = ComputeRms(_framePcm) >= vadThreshold;
            }

            if (shouldTransmit)
            {
                IsTransmitting = true;
                _wasTransmitting = true;
                _lastTxChannel = ActiveSendChannel;
                int len = _codec!.Encode(_framePcm, _opusOut);
                if (len > 0)
                {
                    OnEncodedFrame?.Invoke(ActiveSendChannel, _opusOut, len, false);
                }
            }
            else
            {
                FinishTransmissionIfNeeded();
            }

            _frameFill = 0;
        }

        private void FinishTransmissionIfNeeded()
        {
            if (!_wasTransmitting)
            {
                IsTransmitting = false;
                return;
            }

            IsTransmitting = false;
            _wasTransmitting = false;

            if (_codec != null && _codec.IsAvailable)
            {
                Array.Clear(_framePcm, 0, _framePcm.Length);
                int len = _codec.Encode(_framePcm, _opusOut);
                if (len > 0)
                {
                    OnEncodedFrame?.Invoke(_lastTxChannel, _opusOut, len, true);
                }
            }
        }

        private static bool IsTextInputOrMenuFocused()
        {
            return (Chat.instance != null && Chat.instance.HasFocus()) ||
                   (Console.instance != null && Console.IsVisible()) ||
                   TextInput.IsVisible() ||
                   Menu.IsVisible();
        }

        private static bool IsPttHeld(TttConfig? cfg, out bool proxHeld, out bool radioHeld)
        {
            if (IsTextInputOrMenuFocused())
            {
                proxHeld = false;
                radioHeld = false;
                return false;
            }

            KeyCode proxKey = cfg?.ProximityPttKeyCode ?? KeyCode.V;
            KeyCode radioKey = cfg?.TraitorRadioPttKeyCode ?? KeyCode.G;

            proxHeld = Input.GetKey(proxKey);
            radioHeld = Input.GetKey(radioKey);
            return proxHeld || radioHeld;
        }

        private static VoiceChannel ResolveSendChannel(bool proxHeld, bool radioHeld)
        {
            if ((ChatIsolationPatches.LocalRoundPhase == RoundPhase.Prep ||
                 ChatIsolationPatches.LocalRoundPhase == RoundPhase.Active) &&
                !ChatIsolationPatches.LocalIsAlive)
            {
                return VoiceChannel.Spectator;
            }

            if (radioHeld &&
                TttEffectiveConfig.Current.TraitorRadioEnabled &&
                ChatIsolationPatches.LocalIsAlive &&
                VoiceRouter.CanUseTraitorChannel(ChatIsolationPatches.LocalRole))
            {
                return VoiceChannel.TraitorRadio;
            }

            return VoiceChannel.Proximity;
        }

        private static float ComputeRms(short[] pcm)
        {
            double sumSq = 0.0;
            for (int i = 0; i < pcm.Length; i++)
            {
                double normalized = pcm[i] / 32768.0;
                sumSq += normalized * normalized;
            }
            return (float)Math.Sqrt(sumSq / pcm.Length);
        }
    }
}
