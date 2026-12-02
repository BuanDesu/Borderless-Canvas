using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BorderlessFlatWindow.Presentation.Audio;

public enum RhineAudioCue
{
    Tick,
    Lock,
    Confirm,
    Back,
    AuthSweep,
    NavStep
}

/// <summary>Zero-dependency procedural 16-bit PCM synthesizer and low-latency polyphonic Windows playback engine.</summary>
public static class RhineAudioEngine
{
    internal const int SampleRate = 44100;
    private const long TickMinIntervalMs = 45;
    private const int VoiceCount = 4;

    private static readonly object Sync = new();
    private static readonly WaveVoice[] Voices = new WaveVoice[VoiceCount];
    private static readonly Dictionary<RhineAudioCue, byte[]> CachedPcm = new();
    private static double cachedVolume = -1;
    private static long lastTickMs;
    private static bool? hasAudioDevice;
    private static int nextVoice;

    public static bool Enabled { get; set; } = true;
    public static double Volume { get; set; } = 0.7;
    public static bool MutedForChecks { get; set; }

    public static void Play(RhineAudioCue cue)
    {
        if (!Enabled || MutedForChecks || Volume <= 0.005 || !OperatingSystem.IsWindows()) return;
        var now = Environment.TickCount64;
        if (cue == RhineAudioCue.Tick && now - lastTickMs < TickMinIntervalMs) return;
        if (cue == RhineAudioCue.Tick) lastTickMs = now;

        byte[] pcm;
        lock (Sync)
        {
            hasAudioDevice ??= waveOutGetNumDevs() > 0;
            if (!hasAudioDevice.Value) return;

            if (Math.Abs(cachedVolume - Volume) > 0.005)
            {
                CachedPcm.Clear();
                cachedVolume = Volume;
            }
            if (!CachedPcm.TryGetValue(cue, out pcm!))
            {
                pcm = SamplesToPcmBytes(SynthesizeSamples(cue, Volume));
                CachedPcm[cue] = pcm;
            }

            PlayInternal(pcm);
        }
    }

    public static void DisposeAll()
    {
        lock (Sync)
        {
            for (var i = 0; i < Voices.Length; i++)
            {
                Voices[i]?.Dispose();
                Voices[i] = null!;
            }
            CachedPcm.Clear();
            cachedVolume = -1;
        }
    }

    /// <summary>Pure PCM generator exposed internally for automated acoustic & envelope regression checks.</summary>
    public static short[] SynthesizeSamples(RhineAudioCue cue, double volume)
    {
        var gain = Math.Clamp(volume, 0, 1);
        var durationSec = cue switch
        {
            RhineAudioCue.Tick => 0.028,
            RhineAudioCue.Lock => 0.088,
            RhineAudioCue.NavStep => 0.068,
            RhineAudioCue.Back => 0.165,
            RhineAudioCue.Confirm => 0.235,
            RhineAudioCue.AuthSweep => 0.280,
            _ => 0.08
        };

        var total = Math.Max(64, (int)(SampleRate * durationSec));
        var buffer = new double[total];

        switch (cue)
        {
            case RhineAudioCue.Tick:
                AddTone(buffer, 0.0, 0.024, 1780, 1780, Waveform.FilteredSquare, 0.10 * gain);
                AddTone(buffer, 0.008, 0.020, 960, 960, Waveform.Triangle, 0.08 * gain);
                break;

            case RhineAudioCue.Lock:
                AddTone(buffer, 0.0, 0.042, 1120, 1180, Waveform.Triangle, 0.16 * gain);
                AddTone(buffer, 0.030, 0.056, 1680, 1680, Waveform.Sine, 0.15 * gain);
                break;

            case RhineAudioCue.NavStep:
                AddTone(buffer, 0.0, 0.036, 980, 1180, Waveform.Sine, 0.13 * gain);
                AddTone(buffer, 0.022, 0.044, 1460, 1460, Waveform.Triangle, 0.08 * gain);
                break;

            case RhineAudioCue.Confirm:
                AddTone(buffer, 0.0, 0.085, 660, 660, Waveform.Triangle, 0.18 * gain);
                AddTone(buffer, 0.060, 0.155, 990, 990, Waveform.Sine, 0.17 * gain);
                AddTone(buffer, 0.105, 0.125, 1320, 1320, Waveform.Sine, 0.09 * gain);
                break;

            case RhineAudioCue.Back:
                AddTone(buffer, 0.0, 0.058, 820, 520, Waveform.Triangle, 0.17 * gain);
                AddTone(buffer, 0.048, 0.115, 510, 460, Waveform.Sine, 0.14 * gain);
                break;

            case RhineAudioCue.AuthSweep:
                AddTone(buffer, 0.0, 0.180, 240, 560, Waveform.Triangle, 0.11 * gain);
                AddTone(buffer, 0.090, 0.185, 880, 1320, Waveform.Sine, 0.15 * gain);
                break;
        }

        // Enforce soft fade-out at the very tail so every clip returns smoothly to 0.
        var tail = Math.Min(total, (int)(SampleRate * 0.006));
        for (var i = 0; i < tail; i++)
        {
            var idx = total - 1 - i;
            buffer[idx] *= (double)i / tail;
        }

        var output = new short[total];
        for (var i = 0; i < total; i++)
            output[i] = (short)Math.Clamp(Math.Round(buffer[i] * short.MaxValue), short.MinValue, short.MaxValue);
        output[0] = 0;
        output[^1] = 0;
        return output;
    }

    private enum Waveform { Sine, Triangle, FilteredSquare }

    private static void AddTone(double[] dst, double startSec, double durSec, double f0, double f1, Waveform wave, double amp)
    {
        var startIdx = Math.Clamp((int)(startSec * SampleRate), 0, dst.Length - 1);
        var count = Math.Clamp((int)(durSec * SampleRate), 1, dst.Length - startIdx);
        var attack = Math.Max(16, (int)(0.004 * SampleRate));
        double phase = 0;

        for (var i = 0; i < count; i++)
        {
            var u = (double)i / count;
            var freq = f0 + (f1 - f0) * u;
            phase += freq / SampleRate;
            phase -= Math.Floor(phase);

            var sample = wave switch
            {
                Waveform.Sine => Math.Sin(phase * 2.0 * Math.PI),
                Waveform.Triangle => 1.0 - 4.0 * Math.Abs(phase - 0.5),
                Waveform.FilteredSquare => Math.Sin(phase * 2.0 * Math.PI) + 0.33 * Math.Sin(phase * 6.0 * Math.PI) + 0.16 * Math.Sin(phase * 10.0 * Math.PI),
                _ => 0
            };

            var envAttack = i < attack ? (double)i / attack : 1.0;
            var envDecay = Math.Exp(-4.8 * u);
            dst[startIdx + i] += sample * amp * envAttack * envDecay;
        }
    }

    private static byte[] SamplesToPcmBytes(short[] samples)
    {
        var bytes = new byte[samples.Length * sizeof(short)];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static void PlayInternal(byte[] pcm)
    {
        // Prefer an idle voice first; fall back round-robin when saturated.
        var slot = -1;
        for (var i = 0; i < Voices.Length; i++)
        {
            if (Voices[i] is null || Voices[i].IsDone)
            {
                slot = i;
                break;
            }
        }
        if (slot < 0)
        {
            slot = nextVoice;
            nextVoice = (nextVoice + 1) % Voices.Length;
        }

        Voices[slot] ??= new WaveVoice();
        Voices[slot].Play(pcm);
    }

    private sealed class WaveVoice : IDisposable
    {
        private nint hWaveOut;
        private nint hdrPtr;
        private nint dataPtr;
        private int dataCapacity;
        private bool prepared;

        internal bool IsDone
        {
            get
            {
                if (hWaveOut == 0 || hdrPtr == 0 || !prepared) return true;
                var flags = Marshal.ReadInt32(hdrPtr, Marshal.OffsetOf<WaveHdr>(nameof(WaveHdr.dwFlags)).ToInt32());
                return (flags & WhdrDone) != 0;
            }
        }

        internal void Play(byte[] pcm)
        {
            if (hWaveOut == 0)
            {
                var fmt = new WaveFormatEx
                {
                    wFormatTag = 1,
                    nChannels = 1,
                    nSamplesPerSec = SampleRate,
                    nAvgBytesPerSec = SampleRate * 2,
                    nBlockAlign = 2,
                    wBitsPerSample = 16,
                    cbSize = 0
                };
                if (waveOutOpen(out hWaveOut, -1, ref fmt, 0, 0, 0) != 0 || hWaveOut == 0)
                {
                    hWaveOut = 0;
                    return;
                }
            }

            if (prepared && !IsDone) _ = waveOutReset(hWaveOut);
            Unprepare();

            if (dataCapacity < pcm.Length)
            {
                if (dataPtr != 0) Marshal.FreeHGlobal(dataPtr);
                dataPtr = Marshal.AllocHGlobal(pcm.Length);
                dataCapacity = pcm.Length;
            }
            Marshal.Copy(pcm, 0, dataPtr, pcm.Length);

            if (hdrPtr == 0) hdrPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());
            var hdr = new WaveHdr { lpData = dataPtr, dwBufferLength = (uint)pcm.Length, dwFlags = 0 };
            Marshal.StructureToPtr(hdr, hdrPtr, false);

            if (waveOutPrepareHeader(hWaveOut, hdrPtr, (uint)Marshal.SizeOf<WaveHdr>()) != 0) return;
            prepared = true;
            if (waveOutWrite(hWaveOut, hdrPtr, (uint)Marshal.SizeOf<WaveHdr>()) != 0) Unprepare();
        }

        private void Unprepare()
        {
            if (!prepared || hWaveOut == 0 || hdrPtr == 0) return;
            _ = waveOutUnprepareHeader(hWaveOut, hdrPtr, (uint)Marshal.SizeOf<WaveHdr>());
            prepared = false;
        }

        public void Dispose()
        {
            if (hWaveOut != 0)
            {
                _ = waveOutReset(hWaveOut);
                Unprepare();
                _ = waveOutClose(hWaveOut);
                hWaveOut = 0;
            }
            if (hdrPtr != 0) { Marshal.FreeHGlobal(hdrPtr); hdrPtr = 0; }
            if (dataPtr != 0) { Marshal.FreeHGlobal(dataPtr); dataPtr = 0; dataCapacity = 0; }
        }
    }

    private const int WhdrDone = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public nint lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public nint dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public nint lpNext;
        public nint reserved;
    }

    [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
    [DllImport("winmm.dll")] private static extern int waveOutOpen(out nint phwo, int uDeviceID, ref WaveFormatEx pwfx, nint dwCallback, nint dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(nint hwo, nint pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(nint hwo, nint pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(nint hwo, nint pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern int waveOutReset(nint hwo);
    [DllImport("winmm.dll")] private static extern int waveOutClose(nint hwo);
}
