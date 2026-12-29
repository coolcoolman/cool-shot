using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SnapShot
{
    /// <summary>
    /// 零第三方依赖原生 Windows WASAPI 音频采集器（支持系统扬声器回环 Loopback 与麦克风 Capture），
    /// 自动将设备原始格式（Float32 / PCM16 / PCM24 / PCM32，任意声道与采样率）转换为 48000Hz 立体声 float。
    /// </summary>
    internal sealed class WasapiAudioSource : IDisposable
    {
        public const int TargetSampleRate = 48000;
        public const int TargetChannels = 2;

        private const int eRender = 0;
        private const int eCapture = 1;
        private const int eConsole = 0;
        private const uint CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
        private const ushort WAVE_FORMAT_PCM = 1;
        private const ushort WAVE_FORMAT_IEEE_FLOAT = 3;
        private const ushort WAVE_FORMAT_EXTENSIBLE = 0xFFFE;

        private static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
        private static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
        private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00AA00389B71");
        private static readonly Guid KSDATAFORMAT_SUBTYPE_PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate([In] ref Guid iid, uint dwClsCtx, IntPtr pActivationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
            [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
            [PreserveSig] int GetStreamLatency(out long phnsLatency);
            [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
            [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr eventHandle);
            [PreserveSig] int GetService([In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            [PreserveSig] int ReleaseBuffer(uint numFramesRead);
            [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }

        private readonly bool _isLoopback;
        private readonly object _lock = new object();
        private readonly float[] _ring = new float[TargetSampleRate * TargetChannels * 3]; // 3 秒环形缓冲
        private int _readPos = 0;
        private int _writePos = 0;
        private int _available = 0;

        private Thread _thread;
        private volatile bool _running = false;
        private volatile bool _paused = false;
        private volatile bool _disposed = false;
        private bool _startedOk = false;

        public bool IsActive { get { return _startedOk && _running && !_disposed; } }

        public WasapiAudioSource(bool isLoopback)
        {
            _isLoopback = isLoopback;
        }

        public bool Start()
        {
            if (_disposed || _running) return _startedOk;
            _running = true;
            ManualResetEvent ready = new ManualResetEvent(false);
            _thread = new Thread((ThreadStart)delegate { CaptureLoop(ready); });
            _thread.IsBackground = true;
            _thread.Priority = ThreadPriority.AboveNormal;
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Name = _isLoopback ? "CoolSnapLoopback" : "CoolSnapMic";
            _thread.Start();
            ready.WaitOne(1500);
            ready.Dispose();
            return _startedOk;
        }

        public void SetPaused(bool paused)
        {
            _paused = paused;
            if (paused)
            {
                lock (_lock)
                {
                    _readPos = 0;
                    _writePos = 0;
                    _available = 0;
                }
            }
        }

        /// <summary>
        /// 从环形缓冲读取最多 frameCount 帧立体声 float 并叠加进 mixBuffer（不足部分保持原值，等效补零）。
        /// </summary>
        public void MixInto(float[] mixBuffer, int frameCount)
        {
            int samplesNeed = frameCount * TargetChannels;
            lock (_lock)
            {
                // 延迟积压保护：若缓冲堆积超过 0.5 秒则丢弃最旧部分保持音画低延迟同步
                int maxKeep = TargetSampleRate * TargetChannels / 2;
                if (_available > maxKeep)
                {
                    int drop = _available - maxKeep / 2;
                    drop &= ~1;
                    _readPos = (_readPos + drop) % _ring.Length;
                    _available -= drop;
                }

                int take = Math.Min(samplesNeed, _available);
                take &= ~1;
                for (int i = 0; i < take; i++)
                {
                    mixBuffer[i] += _ring[_readPos];
                    _readPos++;
                    if (_readPos >= _ring.Length) _readPos = 0;
                }
                _available -= take;
            }
        }

        private void PushSamples(float[] samples, int count)
        {
            if (_paused || count <= 0) return;
            lock (_lock)
            {
                for (int i = 0; i < count; i++)
                {
                    if (_available >= _ring.Length)
                    {
                        _readPos++;
                        if (_readPos >= _ring.Length) _readPos = 0;
                        _available--;
                    }
                    _ring[_writePos] = samples[i];
                    _writePos++;
                    if (_writePos >= _ring.Length) _writePos = 0;
                    _available++;
                }
            }
        }

        private void CaptureLoop(ManualResetEvent ready)
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            IntPtr pMixFmt = IntPtr.Zero;
            try
            {
                Type enumType = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator);
                if (enumType == null) { ready.Set(); return; }
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType);
                int hr = enumerator.GetDefaultAudioEndpoint(_isLoopback ? eRender : eCapture, eConsole, out device);
                if (hr < 0 || device == null) { ready.Set(); return; }

                Guid iidClient = IID_IAudioClient;
                object clientObj;
                hr = device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out clientObj);
                if (hr < 0 || clientObj == null) { ready.Set(); return; }
                client = (IAudioClient)clientObj;

                hr = client.GetMixFormat(out pMixFmt);
                if (hr < 0 || pMixFmt == IntPtr.Zero) { ready.Set(); return; }

                ushort fmtTag = (ushort)Marshal.ReadInt16(pMixFmt, 0);
                int srcChannels = Marshal.ReadInt16(pMixFmt, 2);
                int srcRate = Marshal.ReadInt32(pMixFmt, 4);
                int blockAlign = Marshal.ReadInt16(pMixFmt, 12);
                int bitsPerSample = Marshal.ReadInt16(pMixFmt, 14);
                int cbSize = Marshal.ReadInt16(pMixFmt, 16);

                bool isFloat = (fmtTag == WAVE_FORMAT_IEEE_FLOAT);
                bool isPcm = (fmtTag == WAVE_FORMAT_PCM);
                if (fmtTag == WAVE_FORMAT_EXTENSIBLE && cbSize >= 22)
                {
                    byte[] guidBytes = new byte[16];
                    Marshal.Copy(IntPtr.Add(pMixFmt, 24), guidBytes, 0, 16);
                    Guid sub = new Guid(guidBytes);
                    isFloat = (sub == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                    isPcm = (sub == KSDATAFORMAT_SUBTYPE_PCM);
                }

                if ((!isFloat && !isPcm) || srcChannels <= 0 || srcRate <= 0 || blockAlign <= 0)
                {
                    ready.Set();
                    return;
                }

                uint flags = _isLoopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0;
                hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 10000000L / 2, 0, pMixFmt, IntPtr.Zero);
                if (hr < 0) { ready.Set(); return; }

                Guid iidCap = IID_IAudioCaptureClient;
                object capObj;
                hr = client.GetService(ref iidCap, out capObj);
                if (hr < 0 || capObj == null) { ready.Set(); return; }
                capture = (IAudioCaptureClient)capObj;

                hr = client.Start();
                if (hr < 0) { ready.Set(); return; }

                _startedOk = true;
                ready.Set();

                byte[] rawBuf = new byte[65536];
                float[] stereoBuf = new float[65536];
                float[] outBuf = new float[65536];
                double resamplePos = 0;

                while (_running && !_disposed)
                {
                    uint packetSize = 0;
                    hr = capture.GetNextPacketSize(out packetSize);
                    if (hr < 0) break;

                    if (packetSize == 0)
                    {
                        Thread.Sleep(5);
                        continue;
                    }

                    while (packetSize > 0 && _running && !_disposed)
                    {
                        IntPtr pData;
                        uint numFrames, bufFlags;
                        ulong devPos, qpcPos;
                        hr = capture.GetBuffer(out pData, out numFrames, out bufFlags, out devPos, out qpcPos);
                        if (hr < 0) { packetSize = 0; break; }
                        try
                        {
                            if (numFrames > 0)
                            {
                                bool isSilent = ((bufFlags & AUDCLNT_BUFFERFLAGS_SILENT) != 0) || (pData == IntPtr.Zero);
                                int needStereo = (int)numFrames * 2;
                                if (stereoBuf.Length < needStereo) stereoBuf = new float[needStereo * 2];

                                if (isSilent)
                                {
                                    Array.Clear(stereoBuf, 0, needStereo);
                                }
                                else
                                {
                                    int byteLen = (int)numFrames * blockAlign;
                                    if (rawBuf.Length < byteLen) rawBuf = new byte[byteLen * 2];
                                    Marshal.Copy(pData, rawBuf, 0, byteLen);
                                    DecodeToStereoFloat(rawBuf, (int)numFrames, srcChannels, blockAlign, bitsPerSample, isFloat, stereoBuf);
                                }

                                if (srcRate == TargetSampleRate)
                                {
                                    PushSamples(stereoBuf, needStereo);
                                }
                                else
                                {
                                    double step = srcRate / (double)TargetSampleRate;
                                    int maxOut = (int)Math.Ceiling((numFrames + 2) / step) * 2 + 4;
                                    if (outBuf.Length < maxOut) outBuf = new float[maxOut * 2];
                                    int oi = 0;
                                    while (resamplePos < numFrames - 1)
                                    {
                                        int i0 = (int)resamplePos;
                                        double frac = resamplePos - i0;
                                        int s0 = i0 * 2;
                                        int s1 = (i0 + 1) * 2;
                                        outBuf[oi++] = (float)(stereoBuf[s0] + (stereoBuf[s1] - stereoBuf[s0]) * frac);
                                        outBuf[oi++] = (float)(stereoBuf[s0 + 1] + (stereoBuf[s1 + 1] - stereoBuf[s0 + 1]) * frac);
                                        resamplePos += step;
                                    }
                                    resamplePos -= numFrames;
                                    if (resamplePos < 0) resamplePos = 0;
                                    PushSamples(outBuf, oi);
                                }
                            }
                        }
                        finally
                        {
                            capture.ReleaseBuffer(numFrames);
                        }
                        capture.GetNextPacketSize(out packetSize);
                    }
                }

                try { client.Stop(); } catch { }
            }
            catch
            {
                ready.Set();
            }
            finally
            {
                if (pMixFmt != IntPtr.Zero) Marshal.FreeCoTaskMem(pMixFmt);
                if (capture != null) Marshal.ReleaseComObject(capture);
                if (client != null) Marshal.ReleaseComObject(client);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        private static void DecodeToStereoFloat(byte[] raw, int frames, int channels, int blockAlign, int bits, bool isFloat, float[] dst)
        {
            int bytesPerSample = bits / 8;
            int di = 0;
            for (int f = 0; f < frames; f++)
            {
                int row = f * blockAlign;
                float l = ReadSample(raw, row, bytesPerSample, isFloat);
                float r = (channels >= 2) ? ReadSample(raw, row + bytesPerSample, bytesPerSample, isFloat) : l;
                dst[di++] = l;
                dst[di++] = r;
            }
        }

        private static float ReadSample(byte[] raw, int offset, int bytesPerSample, bool isFloat)
        {
            if (isFloat && bytesPerSample == 4)
            {
                return BitConverter.ToSingle(raw, offset);
            }
            if (bytesPerSample == 2)
            {
                return BitConverter.ToInt16(raw, offset) / 32768f;
            }
            if (bytesPerSample == 3)
            {
                int v = (raw[offset] << 8) | (raw[offset + 1] << 16) | (raw[offset + 2] << 24);
                return (v >> 8) / 8388608f;
            }
            if (bytesPerSample == 4)
            {
                return BitConverter.ToInt32(raw, offset) / 2147483648f;
            }
            return 0f;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;
            if (_thread != null && _thread.IsAlive && Thread.CurrentThread != _thread)
            {
                _thread.Join(1200);
            }
        }
    }

    /// <summary>
    /// 双路音频软混音器：按统一墙钟节拍输出 48000Hz 立体声 16-bit PCM（无信号自动补静音，保证音画同步）。
    /// </summary>
    internal sealed class AudioMixerEngine : IDisposable
    {
        private readonly WasapiAudioSource _speaker;
        private readonly WasapiAudioSource _mic;
        private float[] _mixBuf;

        public bool HasAnySource
        {
            get { return (_speaker != null && _speaker.IsActive) || (_mic != null && _mic.IsActive); }
        }

        public AudioMixerEngine(bool enableSpeaker, bool enableMic)
        {
            if (enableSpeaker)
            {
                _speaker = new WasapiAudioSource(true);
                if (!_speaker.Start()) { _speaker.Dispose(); _speaker = null; }
            }
            if (enableMic)
            {
                _mic = new WasapiAudioSource(false);
                if (!_mic.Start()) { _mic.Dispose(); _mic = null; }
            }
            _mixBuf = new float[4096 * WasapiAudioSource.TargetChannels];
        }

        public void SetPaused(bool paused)
        {
            if (_speaker != null) _speaker.SetPaused(paused);
            if (_mic != null) _mic.SetPaused(paused);
        }

        public int PullMixedPcm16(int frameCount, byte[] outPcm16)
        {
            int samples = frameCount * WasapiAudioSource.TargetChannels;
            if (_mixBuf.Length < samples) _mixBuf = new float[samples * 2];
            Array.Clear(_mixBuf, 0, samples);

            if (_speaker != null) _speaker.MixInto(_mixBuf, frameCount);
            if (_mic != null) _mic.MixInto(_mixBuf, frameCount);

            int oi = 0;
            for (int i = 0; i < samples; i++)
            {
                float s = _mixBuf[i];
                if (s > 1f) s = 1f;
                else if (s < -1f) s = -1f;
                short v = (short)Math.Round(s * 32767f);
                outPcm16[oi++] = (byte)(v & 0xFF);
                outPcm16[oi++] = (byte)((v >> 8) & 0xFF);
            }
            return oi;
        }

        public void Dispose()
        {
            if (_speaker != null) _speaker.Dispose();
            if (_mic != null) _mic.Dispose();
        }
    }

    /// <summary>
    /// 零 WPF、零第三方依赖的原生 winmm.dll waveOut PCM 音频播放器（用于 MP4 预览窗同步播放音轨）。
    /// </summary>
    internal sealed class WaveOutPlayer : IDisposable
    {
        private const int CALLBACK_NULL = 0;
        private const int WHDR_DONE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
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
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr phwo, int uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, int fdwOpen);
        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutPause(IntPtr hwo);
        [DllImport("winmm.dll")]
        private static extern int waveOutRestart(IntPtr hwo);
        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hwo);

        private IntPtr _hwo = IntPtr.Zero;
        private readonly List<IntPtr> _inFlightHdrs = new List<IntPtr>();
        private readonly List<IntPtr> _inFlightBufs = new List<IntPtr>();
        private readonly object _lock = new object();
        private readonly int _hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
        private bool _disposed = false;

        public bool IsOpen { get { return _hwo != IntPtr.Zero && !_disposed; } }

        public WaveOutPlayer(int sampleRate, int channels, int bitsPerSample)
        {
            WAVEFORMATEX wfx = new WAVEFORMATEX
            {
                wFormatTag = 1,
                nChannels = (ushort)channels,
                nSamplesPerSec = (uint)sampleRate,
                nBlockAlign = (ushort)(channels * (bitsPerSample / 8)),
                nAvgBytesPerSec = (uint)(sampleRate * channels * (bitsPerSample / 8)),
                wBitsPerSample = (ushort)bitsPerSample,
                cbSize = 0
            };
            IntPtr h;
            if (waveOutOpen(out h, -1, ref wfx, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL) == 0)
            {
                _hwo = h;
            }
        }

        private void ReclaimFinished()
        {
            for (int i = _inFlightHdrs.Count - 1; i >= 0; i--)
            {
                IntPtr pHdr = _inFlightHdrs[i];
                // 通过 struct 读取 dwFlags
                WAVEHDR wh = (WAVEHDR)Marshal.PtrToStructure(pHdr, typeof(WAVEHDR));
                if ((wh.dwFlags & WHDR_DONE) != 0)
                {
                    waveOutUnprepareHeader(_hwo, pHdr, _hdrSize);
                    Marshal.FreeHGlobal(pHdr);
                    Marshal.FreeHGlobal(_inFlightBufs[i]);
                    _inFlightHdrs.RemoveAt(i);
                    _inFlightBufs.RemoveAt(i);
                }
            }
        }

        public void WritePcm(byte[] pcm, int offset, int count)
        {
            if (_disposed || _hwo == IntPtr.Zero || pcm == null || count <= 0) return;
            lock (_lock)
            {
                ReclaimFinished();
                // 防止缓冲无限堆积
                if (_inFlightHdrs.Count > 24) return;

                IntPtr pBuf = Marshal.AllocHGlobal(count);
                Marshal.Copy(pcm, offset, pBuf, count);
                WAVEHDR wh = new WAVEHDR
                {
                    lpData = pBuf,
                    dwBufferLength = (uint)count,
                    dwFlags = 0
                };
                IntPtr pHdr = Marshal.AllocHGlobal(_hdrSize);
                Marshal.StructureToPtr(wh, pHdr, false);
                if (waveOutPrepareHeader(_hwo, pHdr, _hdrSize) == 0 && waveOutWrite(_hwo, pHdr, _hdrSize) == 0)
                {
                    _inFlightHdrs.Add(pHdr);
                    _inFlightBufs.Add(pBuf);
                }
                else
                {
                    Marshal.FreeHGlobal(pHdr);
                    Marshal.FreeHGlobal(pBuf);
                }
            }
        }

        public void Pause()
        {
            if (_hwo != IntPtr.Zero && !_disposed) waveOutPause(_hwo);
        }

        public void Resume()
        {
            if (_hwo != IntPtr.Zero && !_disposed) waveOutRestart(_hwo);
        }

        public void Reset()
        {
            if (_hwo == IntPtr.Zero || _disposed) return;
            lock (_lock)
            {
                waveOutReset(_hwo);
                for (int i = _inFlightHdrs.Count - 1; i >= 0; i--)
                {
                    waveOutUnprepareHeader(_hwo, _inFlightHdrs[i], _hdrSize);
                    Marshal.FreeHGlobal(_inFlightHdrs[i]);
                    Marshal.FreeHGlobal(_inFlightBufs[i]);
                }
                _inFlightHdrs.Clear();
                _inFlightBufs.Clear();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_hwo != IntPtr.Zero)
            {
                Reset();
                waveOutClose(_hwo);
                _hwo = IntPtr.Zero;
            }
        }
    }
}
