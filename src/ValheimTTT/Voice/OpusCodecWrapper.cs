using System;
using Concentus.Enums;
using Concentus.Structs;
using ValheimTTT.Core;

namespace ValheimTTT.Voice
{
    public sealed class OpusCodecWrapper : IDisposable
    {
        public const int SampleRate = TttConstants.VoiceSampleRate;
        public const int Channels = 1;
        public const int FrameSamples = TttConstants.VoiceFrameSamples;
        public const int BitrateBps = TttConstants.VoiceBitrateBps;

        private readonly OpusEncoder _encoder;
        private readonly OpusDecoder _decoder;
        private readonly object _encodeLock = new object();
        private readonly object _decodeLock = new object();
        private bool _disposed;

        public OpusCodecWrapper()
        {
            _encoder = new OpusEncoder(SampleRate, Channels, OpusApplication.OPUS_APPLICATION_VOIP)
            {
                Bitrate = BitrateBps,
                UseVBR = true,
                UseInbandFEC = true,
                PacketLossPercent = 10
            };

            _decoder = new OpusDecoder(SampleRate, Channels);
        }

        public int Encode(short[] pcm960, byte[] opusOut)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(OpusCodecWrapper));
            }
            if (pcm960 == null || pcm960.Length < FrameSamples)
            {
                throw new ArgumentException($"Expected at least {FrameSamples} PCM samples.", nameof(pcm960));
            }
            if (opusOut == null || opusOut.Length == 0)
            {
                throw new ArgumentException("Output buffer must be non-empty.", nameof(opusOut));
            }

            lock (_encodeLock)
            {
                return _encoder.Encode(pcm960, 0, FrameSamples, opusOut, 0, opusOut.Length);
            }
        }

        public int Decode(byte[]? opusIn, int length, short[] pcmOut960, bool decodeFec = false)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(OpusCodecWrapper));
            }
            if (pcmOut960 == null || pcmOut960.Length < FrameSamples)
            {
                throw new ArgumentException($"Expected at least {FrameSamples} PCM output samples.", nameof(pcmOut960));
            }

            lock (_decodeLock)
            {
                if (opusIn == null || length <= 0)
                {
                    return _decoder.Decode(null, 0, 0, pcmOut960, 0, FrameSamples, decodeFec);
                }

                int safeLength = length > opusIn.Length ? opusIn.Length : length;
                return _decoder.Decode(opusIn, 0, safeLength, pcmOut960, 0, FrameSamples, decodeFec);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            (_encoder as IDisposable)?.Dispose();
            (_decoder as IDisposable)?.Dispose();
        }
    }
}
