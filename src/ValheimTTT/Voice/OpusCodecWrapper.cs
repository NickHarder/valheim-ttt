using System;
using System.Runtime.CompilerServices;
using System.Threading;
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

        private static int _initWarningLogged;

        // Stored as object? so type-loading OpusCodecWrapper never triggers an uncaught
        // TypeLoadException/FileNotFoundException if Concentus fails to bind at runtime.
        private object? _encoder;
        private object? _decoder;
        private readonly object _encodeLock = new object();
        private readonly object _decodeLock = new object();
        private bool _disposed;

        public bool IsAvailable => !_disposed && _encoder != null && _decoder != null;

        public OpusCodecWrapper()
        {
            try
            {
                InitializeConcentusCore();
            }
            catch (Exception ex)
            {
                _encoder = null;
                _decoder = null;
                LogCodecUnavailableOnce(ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void InitializeConcentusCore()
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
                if (_encoder == null)
                {
                    return 0;
                }

                try
                {
                    return EncodeConcentusCore(_encoder, pcm960, opusOut);
                }
                catch (Exception ex)
                {
                    _encoder = null;
                    LogCodecUnavailableOnce(ex);
                    return 0;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int EncodeConcentusCore(object encoderObj, short[] pcm960, byte[] opusOut)
        {
            return ((OpusEncoder)encoderObj).Encode(pcm960, 0, FrameSamples, opusOut, 0, opusOut.Length);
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
                if (_decoder == null)
                {
                    return 0;
                }

                try
                {
                    return DecodeConcentusCore(_decoder, opusIn, length, pcmOut960, decodeFec);
                }
                catch (Exception ex)
                {
                    _decoder = null;
                    LogCodecUnavailableOnce(ex);
                    return 0;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int DecodeConcentusCore(object decoderObj, byte[]? opusIn, int length, short[] pcmOut960, bool decodeFec)
        {
            var decoder = (OpusDecoder)decoderObj;
            if (opusIn == null || length <= 0)
            {
                return decoder.Decode(null, 0, 0, pcmOut960, 0, FrameSamples, decodeFec);
            }

            int safeLength = length > opusIn.Length ? opusIn.Length : length;
            return decoder.Decode(opusIn, 0, safeLength, pcmOut960, 0, FrameSamples, decodeFec);
        }

        private static void LogCodecUnavailableOnce(Exception ex)
        {
            if (Interlocked.CompareExchange(ref _initWarningLogged, 1, 0) != 0)
            {
                return;
            }

            string msg = $"[ValheimTTT] Opus voice codec unavailable ({ex.GetType().Name}: {ex.Message}); continuing cleanly with voice audio disabled.";
            TryLogWarningSafe(msg);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryLogWarningSafe(string message)
        {
            try
            {
                Jotunn.Logger.LogWarning(message);
            }
            catch
            {
                // Safe outside BepInEx/Unity runtime (e.g., headless xUnit tests).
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
            _encoder = null;
            _decoder = null;
        }
    }
}
