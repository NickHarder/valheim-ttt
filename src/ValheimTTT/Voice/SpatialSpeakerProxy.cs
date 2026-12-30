using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;

namespace ValheimTTT.Voice
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class SpatialSpeakerProxy : MonoBehaviour
    {
        // 60ms jitter prebuffer (3 x 20ms frames at 48kHz) inside a power-of-two circular SPSC buffer.
        private const int JitterPrebufferSamples = TttConstants.VoiceFrameSamples * 3;      // 2880 samples = 60ms
        private const int MaxBufferedBeforeTrimSamples = TttConstants.VoiceFrameSamples * 8; // 7680 samples = 160ms
        private const int RingCapacity = 32768;                                              // 2^15 (~682ms at 48kHz)
        private const int RingMask = RingCapacity - 1;
        private const int MaxPlcGapFrames = 5;
        private const int SharedCarrierSamples = 1024;

        private static AudioClip? _sharedCarrierClip;

        private AudioSource? _audioSource;
        private OpusCodecWrapper? _codec;

        private readonly float[] _ring = new float[RingCapacity];
        private int _writeIndex;
        private int _readIndex;
        // 0 = buffering (default even under GetUninitializedObject), 1 = actively draining/playing.
        private int _isPlaying;
        // 0 = no active stream / EOT received, 1 = actively receiving sequence frames.
        private int _hasSequence;
        private volatile int _outputSampleRate = TttConstants.VoiceSampleRate;
        private double _resamplePhase;

        private readonly short[] _decodePcm = new short[TttConstants.VoiceFrameSamples];
        private readonly short[] _fecPcm = new short[TttConstants.VoiceFrameSamples];
        private readonly short[] _plcPcm = new short[TttConstants.VoiceFrameSamples];

        private uint _expectedSequence;

        internal int BufferedSampleCount
        {
            get
            {
                int write = Volatile.Read(ref _writeIndex);
                int read = Volatile.Read(ref _readIndex);
                return (write - read) & RingMask;
            }
        }

        internal bool IsBufferingForTest => Volatile.Read(ref _isPlaying) == 0;

        internal static SpatialSpeakerProxy CreateForTest()
        {
            var proxy = (SpatialSpeakerProxy)RuntimeHelpers.GetUninitializedObject(typeof(SpatialSpeakerProxy));
            FieldInfo? ringField = typeof(SpatialSpeakerProxy).GetField(nameof(_ring), BindingFlags.Instance | BindingFlags.NonPublic);
            ringField?.SetValue(proxy, new float[RingCapacity]);
            proxy._writeIndex = 0;
            proxy._readIndex = 0;
            proxy._isPlaying = 0;
            proxy._hasSequence = 0;
            proxy._outputSampleRate = TttConstants.VoiceSampleRate;
            proxy._resamplePhase = 0.0;
            proxy._expectedSequence = 0;
            return proxy;
        }

        private static AudioClip GetOrCreateSharedCarrierClip()
        {
            if (_sharedCarrierClip == null)
            {
                // Shared looping, non-streaming constant-1.0f carrier multiplied inside OnAudioFilterRead.
                AudioClip clip = AudioClip.Create(
                    "TTT_DummyCarrier",
                    SharedCarrierSamples,
                    1,
                    TttConstants.VoiceSampleRate,
                    stream: false);

                float[] ones = new float[SharedCarrierSamples];
                for (int i = 0; i < ones.Length; i++)
                {
                    ones[i] = 1.0f;
                }
                clip.SetData(ones, 0);
                clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
                _sharedCarrierClip = clip;
            }

            return _sharedCarrierClip;
        }

        private void Awake()
        {
            int rate = AudioSettings.outputSampleRate;
            _outputSampleRate = rate > 0 ? rate : TttConstants.VoiceSampleRate;
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigChanged;

            try
            {
                _codec = new OpusCodecWrapper();
            }
            catch (Exception ex)
            {
                _codec = null;
                Jotunn.Logger.LogWarning($"[ValheimTTT] Voice speaker proxy codec init failed ({ex.Message}); playback disabled.");
            }
            _audioSource = GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
            }

            _audioSource.clip = GetOrCreateSharedCarrierClip();
            _audioSource.loop = true;
            _audioSource.playOnAwake = false;
            _audioSource.spatialBlend = 1.0f;
            _audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
            _audioSource.minDistance = 2.0f;
            _audioSource.maxDistance = GetEffectiveProximityMaxMeters();
            _audioSource.dopplerLevel = 0.0f;
            _audioSource.Play();
        }

        private static float GetEffectiveProximityMaxMeters()
        {
            float maxDist = TttEffectiveConfig.Current.ProximityMaxMeters;
            return !float.IsNaN(maxDist) && !float.IsInfinity(maxDist) && maxDist > 0f
                ? maxDist
                : TttConstants.VoiceProximityMeters;
        }

        private void OnAudioConfigChanged(bool deviceWasChanged)
        {
            int rate = AudioSettings.outputSampleRate;
            _outputSampleRate = rate > 0 ? rate : TttConstants.VoiceSampleRate;
        }

        private void OnDestroy()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigChanged;

            if (_audioSource != null)
            {
                _audioSource.Stop();
                _audioSource.clip = null;
            }

            _codec?.Dispose();
            _codec = null;
        }

        public void PushOpusFrame(uint sequence, byte[] opusBytes, int length, bool isSpatial3D, Vector3 worldPos)
        {
            if (_codec == null || !_codec.IsAvailable || opusBytes == null || length <= 0)
            {
                return;
            }

            if (_audioSource != null)
            {
                _audioSource.spatialBlend = isSpatial3D ? 1.0f : 0.0f;
                _audioSource.maxDistance = GetEffectiveProximityMaxMeters();
                if (isSpatial3D)
                {
                    transform.position = worldPos;
                }
                if (!_audioSource.isPlaying)
                {
                    _audioSource.Play();
                }
            }

            if (Volatile.Read(ref _hasSequence) == 0)
            {
                Volatile.Write(ref _hasSequence, 1);
                _expectedSequence = sequence;
            }
            else
            {
                int seqDiff = unchecked((int)(sequence - _expectedSequence));
                if (seqDiff > 0)
                {
                    uint missing = (uint)seqDiff;
                    if (missing > 16)
                    {
                        // Stream reset after long silence / discontinuity.
                        _expectedSequence = sequence;
                    }
                    else
                    {
                        int gapCount = (int)Math.Min(missing, MaxPlcGapFrames);
                        if (gapCount == 1)
                        {
                            // Attempt In-Band FEC recovery from the newly arrived packet first.
                            int fecSamples = _codec.Decode(opusBytes, length, _fecPcm, decodeFec: true);
                            if (fecSamples > 0)
                            {
                                WritePcmToRing(_fecPcm, fecSamples);
                            }
                        }
                        else
                        {
                            for (int g = 0; g < gapCount; g++)
                            {
                                int plcSamples = _codec.Decode(null, 0, _plcPcm, decodeFec: false);
                                if (plcSamples > 0)
                                {
                                    WritePcmToRing(_plcPcm, plcSamples);
                                }
                            }
                        }

                        _expectedSequence = sequence;
                    }
                }
                else if (seqDiff < 0)
                {
                    // Out-of-order late frame already concealed; drop.
                    return;
                }
            }

            int decoded = _codec.Decode(opusBytes, length, _decodePcm, decodeFec: false);
            if (decoded > 0)
            {
                WritePcmToRing(_decodePcm, decoded);
            }

            _expectedSequence = sequence + 1;
        }

        public void NotifyEndOfTransmission()
        {
            Volatile.Write(ref _hasSequence, 0);

            // Do NOT force buffering = true here: let OnAudioFilterRead naturally drain every
            // remaining sample in _ring down to 0 before transitioning back to buffering.
            // If a very short (<60ms) utterance ended before reaching the prebuffer threshold,
            // release it for drain so no ghost audio remains queued in the ring.
            if (BufferedSampleCount > 0)
            {
                Volatile.Write(ref _isPlaying, 1);
            }
        }

        internal void EnqueuePcmForTest(float[] pcm, int count)
        {
            if (pcm == null || count <= 0 || _ring == null)
            {
                return;
            }

            float[] ring = _ring;
            int toWrite = count > pcm.Length ? pcm.Length : count;

            int read = Volatile.Read(ref _readIndex);
            int write = Volatile.Read(ref _writeIndex);

            int buffered = (write - read) & RingMask;
            int free = (RingCapacity - 1) - buffered;
            if (free <= 0)
            {
                return;
            }
            if (toWrite > free)
            {
                toWrite = free;
            }

            for (int i = 0; i < toWrite; i++)
            {
                ring[write] = pcm[i];
                write = (write + 1) & RingMask;
            }

            Volatile.Write(ref _writeIndex, write);

            if (Volatile.Read(ref _isPlaying) == 0 && buffered + toWrite >= JitterPrebufferSamples)
            {
                Volatile.Write(ref _isPlaying, 1);
            }
        }

        private void WritePcmToRing(short[] pcm, int count)
        {
            if (_ring == null)
            {
                return;
            }

            float[] ring = _ring;
            int read = Volatile.Read(ref _readIndex);
            int write = Volatile.Read(ref _writeIndex);

            int buffered = (write - read) & RingMask;
            int free = (RingCapacity - 1) - buffered;
            if (free <= 0)
            {
                return;
            }
            if (count > free)
            {
                count = free;
            }

            for (int i = 0; i < count; i++)
            {
                ring[write] = pcm[i] / 32768f;
                write = (write + 1) & RingMask;
            }

            Volatile.Write(ref _writeIndex, write);

            if (Volatile.Read(ref _isPlaying) == 0 && buffered + count >= JitterPrebufferSamples)
            {
                Volatile.Write(ref _isPlaying, 1);
            }
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            ReadAudioFilterSamples(data, channels);
        }

        internal void ReadAudioFilterSamples(float[] data, int channels)
        {
            if (channels <= 0 || data == null || data.Length == 0 || _ring == null)
            {
                return;
            }

            float[] ring = _ring;
            int frames = data.Length / channels;

            if (Volatile.Read(ref _isPlaying) == 0)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    data[i] = 0f;
                }
                return;
            }

            int read = Volatile.Read(ref _readIndex);
            int write = Volatile.Read(ref _writeIndex);
            int available = (write - read) & RingMask;

            if (available == 0)
            {
                Volatile.Write(ref _readIndex, read);
                Volatile.Write(ref _isPlaying, 0);
                _resamplePhase = 0.0;

                int postAvailable = (Volatile.Read(ref _writeIndex) - read) & RingMask;
                if (postAvailable > 0 &&
                    (Volatile.Read(ref _hasSequence) == 0 || postAvailable >= JitterPrebufferSamples))
                {
                    Volatile.Write(ref _isPlaying, 1);
                }

                for (int i = 0; i < data.Length; i++)
                {
                    data[i] = 0f;
                }
                return;
            }

            // Burst overflow lag self-heal: if network jitter builds >160ms of backlog,
            // advance consumer read cursor to 60ms behind write while preserving SPSC ownership.
            if (available > MaxBufferedBeforeTrimSamples)
            {
                read = (write - JitterPrebufferSamples) & RingMask;
                available = JitterPrebufferSamples;
                _resamplePhase = 0.0;
            }

            int outRate = _outputSampleRate;
            if (outRate <= 0)
            {
                outRate = TttConstants.VoiceSampleRate;
            }

            int sampleOffset = 0;
            bool drainedToEmpty = false;

            if (outRate == TttConstants.VoiceSampleRate)
            {
                for (int f = 0; f < frames; f++)
                {
                    float sample;
                    if (available > 0)
                    {
                        sample = ring[read];
                        read = (read + 1) & RingMask;
                        available--;
                    }
                    else
                    {
                        sample = 0f;
                        drainedToEmpty = true;
                    }

                    for (int ch = 0; ch < channels; ch++)
                    {
                        data[sampleOffset + ch] *= sample;
                    }
                    sampleOffset += channels;
                }
            }
            else
            {
                double step = (double)TttConstants.VoiceSampleRate / outRate;
                double phase = _resamplePhase;

                for (int f = 0; f < frames; f++)
                {
                    float sample;
                    if (available > 0)
                    {
                        float s0 = ring[read];
                        float s1 = available > 1 ? ring[(read + 1) & RingMask] : s0;
                        float frac = (float)phase;
                        sample = s0 + ((s1 - s0) * frac);

                        phase += step;
                        int whole = (int)phase;
                        if (whole > 0)
                        {
                            phase -= whole;
                            if (whole >= available)
                            {
                                read = (read + available) & RingMask;
                                available = 0;
                                phase = 0.0;
                            }
                            else
                            {
                                read = (read + whole) & RingMask;
                                available -= whole;
                            }
                        }
                    }
                    else
                    {
                        sample = 0f;
                        drainedToEmpty = true;
                        phase = 0.0;
                    }

                    for (int ch = 0; ch < channels; ch++)
                    {
                        data[sampleOffset + ch] *= sample;
                    }
                    sampleOffset += channels;
                }

                _resamplePhase = phase;
            }

            // Always publish consumer read cursor BEFORE clearing _isPlaying, then re-check
            // write cursor so concurrent short utterances can never be stranded.
            Volatile.Write(ref _readIndex, read);

            if (drainedToEmpty || (available == 0 && Volatile.Read(ref _hasSequence) == 0))
            {
                Volatile.Write(ref _isPlaying, 0);
                _resamplePhase = 0.0;

                int postAvailable = (Volatile.Read(ref _writeIndex) - read) & RingMask;
                if (postAvailable > 0 &&
                    (Volatile.Read(ref _hasSequence) == 0 || postAvailable >= JitterPrebufferSamples))
                {
                    Volatile.Write(ref _isPlaying, 1);
                }
            }
        }
    }
}
