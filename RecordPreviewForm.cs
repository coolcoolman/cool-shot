using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapShot
{
    /// <summary>
    /// 零 WPF、零硬解驱动依赖的纯软件 Media Foundation MP4 帧读取器（IMFSourceReader）。
    /// 彻底避开 WPF MediaElement / wmp.dll / IntelControlLib.dll 触发的 ucrtbase 0xc0000409 闪退！
    /// </summary>
    internal sealed class SoftwareMp4Reader : IDisposable
    {
        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_NOSOCKET = 0x1;
        private const uint MF_SOURCE_READER_FIRST_VIDEO_STREAM = 0xFFFFFFFC;
        private const uint MF_SOURCE_READER_FIRST_AUDIO_STREAM = 0xFFFFFFFD;
        private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
        private const uint MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED = 0x00000020;

        private static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFAudioFormat_PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");
        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        private static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid MF_MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid MF_MT_MINIMUM_DISPLAY_APERTURE = new Guid("d7388766-18fe-48c6-a177-ee894867c8c4");
        private static readonly Guid MF_PD_DURATION = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
        private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");
        private static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
        private static readonly Guid GUID_NULL = Guid.Empty;

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(uint version, uint dwFlags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL(
            string pwszURL,
            IMFAttributes pAttributes,
            out IMFSourceReader ppSourceReader);

        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFAttributes
        {
            void _GetItem();
            void _GetItemType();
            void _CompareItem();
            void _Compare();
            [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
            void _GetDouble();
            void _GetGUID();
            void _GetStringLength();
            void _GetString();
            void _GetAllocatedString();
            void _GetBlobSize();
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            void _GetAllocatedBlob();
            void _GetUnknown();
            void _SetItem();
            void _DeleteItem();
            void _DeleteAllItems();
            [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
            void _SetDouble();
            [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        }

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            void _GetItem();
            void _GetItemType();
            void _CompareItem();
            void _Compare();
            [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
            void _GetDouble();
            void _GetGUID();
            void _GetStringLength();
            void _GetString();
            void _GetAllocatedString();
            void _GetBlobSize();
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            void _GetAllocatedBlob();
            void _GetUnknown();
            void _SetItem();
            void _DeleteItem();
            void _DeleteAllItems();
            [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
            void _SetDouble();
            [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        }

        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
            [PreserveSig] int Unlock();
            [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
            [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
            [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
        }

        [ComImport, Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMF2DBuffer
        {
            [PreserveSig] int Lock2D(out IntPtr pbScanline0, out int plPitch);
            [PreserveSig] int Unlock2D();
            [PreserveSig] int GetScanline0AndPitch(out IntPtr pbScanline0, out int plPitch);
            [PreserveSig] int IsContiguousFormat([MarshalAs(UnmanagedType.Bool)] out bool pfIsContiguous);
            [PreserveSig] int GetContiguousLength(out uint pcbLength);
            [PreserveSig] int ContiguousCopyTo(IntPtr pbDestBuffer, uint cbDestBuffer);
            [PreserveSig] int ContiguousCopyFrom(IntPtr pbSrcBuffer, uint cbSrcBuffer);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            void _GetItem();
            void _GetItemType();
            void _CompareItem();
            void _Compare();
            void _GetUINT32();
            void _GetUINT64();
            void _GetDouble();
            void _GetGUID();
            void _GetStringLength();
            void _GetString();
            void _GetAllocatedString();
            void _GetBlobSize();
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            void _GetAllocatedBlob();
            void _GetUnknown();
            void _SetItem();
            void _DeleteItem();
            void _DeleteAllItems();
            void _SetUINT32();
            void _SetUINT64();
            void _SetDouble();
            void _SetGUID();
            void _SetString();
            void _SetBlob();
            void _SetUnknown();
            void _LockStore();
            void _UnlockStore();
            void _GetCount();
            void _GetItemByIndex();
            void _CopyAllItems();
            void _GetSampleFlags();
            void _SetSampleFlags();
            void _GetSampleTime();
            void _SetSampleTime();
            void _GetSampleDuration();
            void _SetSampleDuration();
            void _GetBufferCount();
            void _GetBufferByIndex();
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
        }

        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSourceReader
        {
            [PreserveSig] int GetStreamSelection(uint dwStreamIndex, out bool pfSelected);
            [PreserveSig] int SetStreamSelection(uint dwStreamIndex, bool fSelected);
            [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType ppMediaType);
            [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType ppMediaType);
            [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
            [PreserveSig] int SetCurrentPosition([In] ref Guid guidTimeFormat, [In] ref PROPVARIANT varPosition);
            [PreserveSig] int ReadSample(uint dwStreamIndex, uint dwControlFlags, out uint pdwActualStreamIndex, out uint pdwStreamFlags, out long pllTimestamp, out IMFSample ppSample);
            [PreserveSig] int Flush(uint dwStreamIndex);
            [PreserveSig] int GetServiceForStream(uint dwStreamIndex, [In] ref Guid guidService, [In] ref Guid riid, out IntPtr ppvObject);
            [PreserveSig] int GetPresentationAttribute(uint dwStreamIndex, [In] ref Guid guidAttribute, out PROPVARIANT pvarAttribute);
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public long hVal;
        }

        private IMFSourceReader _reader;
        private bool _mfStarted = false;
        private bool _disposed = false;
        private int _width;
        private int _height;
        private int _codedWidth;
        private int _codedHeight;
        private int _cropX;
        private int _cropY;
        private int _defaultStride;
        private double _fps = 15.0;
        private long _durationHns = 0;
        private IMFSourceReader _audioReader;
        private bool _hasAudio = false;
        private int _audioSampleRate = 48000;
        private int _audioChannels = 2;

        public int Width { get { return _width; } }
        public int Height { get { return _height; } }
        public double Fps { get { return _fps; } }
        public bool HasAudio { get { return _hasAudio; } }
        public int AudioSampleRate { get { return _audioSampleRate; } }
        public int AudioChannels { get { return _audioChannels; } }
        public TimeSpan Duration { get { return TimeSpan.FromTicks(Math.Max(0, _durationHns)); } }

        private void UpdateCurrentMediaInfo()
        {
            if (_reader == null) return;
            IMFMediaType curType = null;
            try
            {
                if (_reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, out curType) != 0 || curType == null)
                    return;

                Guid gSize = MF_MT_FRAME_SIZE;
                ulong packed;
                if (curType.GetUINT64(ref gSize, out packed) == 0)
                {
                    _codedWidth = (int)(packed >> 32);
                    _codedHeight = (int)(packed & 0xFFFFFFFF);
                    _width = _codedWidth;
                    _height = _codedHeight;
                }
                _cropX = 0;
                _cropY = 0;

                // 若视频存在裁剪区域（例如 H.264 宏块对齐），使用可见显示区域尺寸
                Guid gAp = MF_MT_MINIMUM_DISPLAY_APERTURE;
                IntPtr pAp = Marshal.AllocHGlobal(16);
                try
                {
                    uint apLen;
                    if (curType.GetBlob(ref gAp, pAp, 16, out apLen) == 0 && apLen == 16)
                    {
                        byte[] apBytes = new byte[16];
                        Marshal.Copy(pAp, apBytes, 0, 16);
                        int ox = BitConverter.ToInt16(apBytes, 2);
                        int oy = BitConverter.ToInt16(apBytes, 6);
                        int aw = BitConverter.ToInt32(apBytes, 8);
                        int ah = BitConverter.ToInt32(apBytes, 12);
                        if (aw > 0 && ah > 0 && ox >= 0 && oy >= 0 && ox + aw <= _codedWidth && oy + ah <= _codedHeight)
                        {
                            _cropX = ox;
                            _cropY = oy;
                            _width = aw;
                            _height = ah;
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pAp);
                }

                Guid gStride = MF_MT_DEFAULT_STRIDE;
                uint uStride;
                if (curType.GetUINT32(ref gStride, out uStride) == 0)
                {
                    _defaultStride = unchecked((int)uStride);
                }
                else
                {
                    _defaultStride = 0;
                }

                Guid gRate = MF_MT_FRAME_RATE;
                ulong rate;
                if (curType.GetUINT64(ref gRate, out rate) == 0)
                {
                    uint num = (uint)(rate >> 32);
                    uint den = (uint)(rate & 0xFFFFFFFF);
                    if (num > 0 && den > 0) _fps = num / (double)den;
                }
            }
            finally
            {
                if (curType != null) Marshal.ReleaseComObject(curType);
            }
        }

        public SoftwareMp4Reader(string path)
        {
            int hr = MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET);
            if (hr < 0) throw new COMException("MFStartup", hr);
            _mfStarted = true;

            IMFAttributes attrs = null;
            IMFMediaType wantType = null;
            try
            {
                Guid kHw = MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS;
                Guid kVp = MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING;
                hr = MFCreateAttributes(out attrs, 2);
                if (hr < 0) throw new COMException("MFCreateAttributes", hr);
                attrs.SetUINT32(ref kHw, 0); // 纯软件解码，绝不加载 IntelControlLib.dll！
                attrs.SetUINT32(ref kVp, 1); // 启用颜色转换 (NV12/YUV420 -> RGB32)

                hr = MFCreateSourceReaderFromURL(path, attrs, out _reader);
                if (hr < 0) throw new COMException("MFCreateSourceReaderFromURL", hr);

                hr = MFCreateMediaType(out wantType);
                if (hr < 0) throw new COMException("MFCreateMediaType", hr);
                Guid gMaj = MF_MT_MAJOR_TYPE;
                Guid gVid = MFMediaType_Video;
                Guid gSub = MF_MT_SUBTYPE;
                Guid gRgb = MFVideoFormat_RGB32;
                wantType.SetGUID(ref gMaj, ref gVid);
                wantType.SetGUID(ref gSub, ref gRgb);
                hr = _reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, IntPtr.Zero, wantType);
                if (hr < 0) throw new COMException("SetCurrentMediaType", hr);

                UpdateCurrentMediaInfo();

                // 获取视频总时长
                PROPVARIANT pv;
                Guid gDur = MF_PD_DURATION;
                if (_reader.GetPresentationAttribute(0xFFFFFFFF, ref gDur, out pv) == 0 && pv.vt == 21) // VT_UI8
                {
                    _durationHns = pv.hVal;
                }

                // 可选初始化独立纯软件音频解码器（用于预览窗同步播声，无音轨自动静默跳过）
                IMFMediaType audWant = null;
                IMFMediaType audCur = null;
                try
                {
                    if (MFCreateSourceReaderFromURL(path, attrs, out _audioReader) == 0 && _audioReader != null)
                    {
                        _audioReader.SetStreamSelection(MF_SOURCE_READER_FIRST_VIDEO_STREAM, false);
                        if (_audioReader.SetStreamSelection(MF_SOURCE_READER_FIRST_AUDIO_STREAM, true) == 0 &&
                            MFCreateMediaType(out audWant) == 0)
                        {
                            Guid gAud = MFMediaType_Audio;
                            Guid gPcm = MFAudioFormat_PCM;
                            Guid gBits = MF_MT_AUDIO_BITS_PER_SAMPLE;
                            Guid gRate = MF_MT_AUDIO_SAMPLES_PER_SECOND;
                            Guid gCh = MF_MT_AUDIO_NUM_CHANNELS;
                            audWant.SetGUID(ref gMaj, ref gAud);
                            audWant.SetGUID(ref gSub, ref gPcm);
                            audWant.SetUINT32(ref gBits, 16);
                            audWant.SetUINT32(ref gRate, 48000);
                            audWant.SetUINT32(ref gCh, 2);
                            if (_audioReader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, IntPtr.Zero, audWant) == 0)
                            {
                                if (_audioReader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, out audCur) == 0 && audCur != null)
                                {
                                    uint sr, ch;
                                    if (audCur.GetUINT32(ref gRate, out sr) == 0 && sr > 0) _audioSampleRate = (int)sr;
                                    if (audCur.GetUINT32(ref gCh, out ch) == 0 && ch > 0) _audioChannels = (int)ch;
                                }
                                _hasAudio = true;
                            }
                        }
                    }
                }
                catch { _hasAudio = false; }
                finally
                {
                    if (audCur != null) Marshal.ReleaseComObject(audCur);
                    if (audWant != null) Marshal.ReleaseComObject(audWant);
                    if (!_hasAudio && _audioReader != null)
                    {
                        Marshal.ReleaseComObject(_audioReader);
                        _audioReader = null;
                    }
                }
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                if (wantType != null) Marshal.ReleaseComObject(wantType);
                if (attrs != null) Marshal.ReleaseComObject(attrs);
            }
        }

        public bool Seek(TimeSpan pos)
        {
            if (_disposed || _reader == null) return false;
            PROPVARIANT pv = new PROPVARIANT();
            pv.vt = 20; // VT_I8
            pv.hVal = Math.Max(0, pos.Ticks);
            Guid fmt = GUID_NULL;
            if (_audioReader != null)
            {
                try { _audioReader.SetCurrentPosition(ref fmt, ref pv); } catch { }
            }
            return _reader.SetCurrentPosition(ref fmt, ref pv) >= 0;
        }

        public bool ReadNextAudio(out byte[] pcmBytes, out int byteCount, out TimeSpan timestamp, out bool endOfStream)
        {
            pcmBytes = null;
            byteCount = 0;
            timestamp = TimeSpan.Zero;
            endOfStream = false;
            if (_disposed || !_hasAudio || _audioReader == null) { endOfStream = true; return false; }

            uint actualStream, flags;
            long ts;
            IMFSample sample;
            int hr = _audioReader.ReadSample(MF_SOURCE_READER_FIRST_AUDIO_STREAM, 0, out actualStream, out flags, out ts, out sample);
            if (hr < 0) return false;
            if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
            {
                endOfStream = true;
                if (sample != null) Marshal.ReleaseComObject(sample);
                return false;
            }
            if (sample == null) return false;

            IMFMediaBuffer buf = null;
            try
            {
                if (sample.ConvertToContiguousBuffer(out buf) < 0 || buf == null) return false;
                IntPtr pData;
                uint maxLen, curLen;
                if (buf.Lock(out pData, out maxLen, out curLen) < 0) return false;
                try
                {
                    if (curLen > 0)
                    {
                        pcmBytes = new byte[curLen];
                        Marshal.Copy(pData, pcmBytes, 0, (int)curLen);
                        byteCount = (int)curLen;
                        timestamp = TimeSpan.FromTicks(Math.Max(0, ts));
                        return true;
                    }
                    return false;
                }
                finally { buf.Unlock(); }
            }
            finally
            {
                if (buf != null) Marshal.ReleaseComObject(buf);
                Marshal.ReleaseComObject(sample);
            }
        }

        public bool ReadNextFrame(Bitmap target, out TimeSpan timestamp, out bool endOfStream)
        {
            timestamp = TimeSpan.Zero;
            endOfStream = false;
            if (_disposed || _reader == null || target == null) return false;

            uint actualStream, flags;
            long ts;
            IMFSample sample;
            int hr = _reader.ReadSample(MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0, out actualStream, out flags, out ts, out sample);
            if (hr < 0) return false;
            if ((flags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0)
            {
                UpdateCurrentMediaInfo();
            }
            if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
            {
                endOfStream = true;
                if (sample != null) Marshal.ReleaseComObject(sample);
                return false;
            }
            if (sample == null) return false;

            IMFMediaBuffer buf = null;
            try
            {
                if (sample.ConvertToContiguousBuffer(out buf) < 0 || buf == null) return false;

                int copyW = Math.Min(target.Width, (_width > 0) ? _width : target.Width);
                int copyH = Math.Min(target.Height, (_height > 0) ? _height : target.Height);
                int copyBytes = copyW * 4;
                if (copyW <= 0 || copyH <= 0) return false;

                // 优先通过 IMF2DBuffer::Lock2D 获取真实首行指针与有符号行步长（自动兼容对齐 padding 与正/负 stride）
                IMF2DBuffer buf2D = buf as IMF2DBuffer;
                if (buf2D != null)
                {
                    IntPtr pScan0;
                    int pitch;
                    if (buf2D.Lock2D(out pScan0, out pitch) == 0 && pScan0 != IntPtr.Zero && pitch != 0)
                    {
                        try
                        {
                            int absPitch = Math.Abs(pitch);
                            int safeBytes = Math.Min(copyBytes, absPitch);
                            BitmapData bd = target.LockBits(new Rectangle(0, 0, target.Width, target.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                            try
                            {
                                IntPtr srcBase = IntPtr.Add(pScan0, _cropY * pitch + _cropX * 4);
                                for (int y = 0; y < copyH; y++)
                                {
                                    NativeMethods.RtlMoveMemory(
                                        IntPtr.Add(bd.Scan0, y * bd.Stride),
                                        IntPtr.Add(srcBase, y * pitch),
                                        new UIntPtr((uint)safeBytes));
                                }
                            }
                            finally
                            {
                                target.UnlockBits(bd);
                            }
                            timestamp = TimeSpan.FromTicks(Math.Max(0, ts));
                            return true;
                        }
                        finally
                        {
                            buf2D.Unlock2D();
                        }
                    }
                }

                // 退回 IMFMediaBuffer::Lock，按 MF_MT_DEFAULT_STRIDE（或 curLen / codedHeight）逐行拷贝
                IntPtr pData;
                uint maxLen, curLen;
                if (buf.Lock(out pData, out maxLen, out curLen) < 0) return false;
                try
                {
                    int refH = (_codedHeight > 0) ? _codedHeight : target.Height;
                    int stride = _defaultStride;
                    if (stride == 0)
                    {
                        stride = (refH > 0 && curLen >= (uint)(copyW * 4 * refH))
                            ? (int)(curLen / (uint)refH)
                            : (copyW * 4);
                    }
                    int absStride = Math.Abs(stride);
                    if (absStride <= 0 || curLen < (uint)(absStride * Math.Max(1, copyH))) return false;

                    int safeBytes = Math.Min(copyBytes, absStride);
                    BitmapData bd = target.LockBits(new Rectangle(0, 0, target.Width, target.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        for (int y = 0; y < copyH; y++)
                        {
                            int srcRow = (stride < 0) ? (refH - 1 - (_cropY + y)) : (_cropY + y);
                            if (srcRow < 0 || srcRow >= refH) continue;
                            NativeMethods.RtlMoveMemory(
                                IntPtr.Add(bd.Scan0, y * bd.Stride),
                                IntPtr.Add(pData, srcRow * absStride + _cropX * 4),
                                new UIntPtr((uint)safeBytes));
                        }
                    }
                    finally
                    {
                        target.UnlockBits(bd);
                    }
                    timestamp = TimeSpan.FromTicks(Math.Max(0, ts));
                    return true;
                }
                finally
                {
                    buf.Unlock();
                }
            }
            finally
            {
                if (buf != null) Marshal.ReleaseComObject(buf);
                Marshal.ReleaseComObject(sample);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_audioReader != null)
            {
                Marshal.ReleaseComObject(_audioReader);
                _audioReader = null;
            }
            if (_reader != null)
            {
                Marshal.ReleaseComObject(_reader);
                _reader = null;
            }
            if (_mfStarted)
            {
                try { MFShutdown(); } catch { }
                _mfStarted = false;
            }
        }
    }

    /// <summary>
    /// QQNT 风格录屏完成预览窗（纯 WinForms + 软件解码，零 WPF / 硬解崩溃风险）：
    /// 支持 MP4 与 GIF 自动循环播放，底部提供「复制」与「下载」。
    /// </summary>
    internal class RecordPreviewForm : Form
    {
        private readonly string _tempFilePath;
        private readonly RecordFormat _format;
        private readonly int _videoW;
        private readonly int _videoH;
        private readonly int _durationSec;
        private readonly float _s;
        private readonly long _fileBytes;

        private readonly Font _fontTitle;
        private readonly Font _fontSub;
        private readonly Font _fontBtn;

        // UI 区域
        private Rectangle _closeRect;
        private Rectangle _videoArea;
        private Rectangle _playBarRect;
        private Rectangle _playBtnRect;
        private Rectangle _seekTrackRect;
        private Rectangle _copyBtnRect;
        private Rectangle _downloadBtnRect;
        private string _hoverId = "";

        // 窗体拖动
        private bool _dragging = false;
        private Point _dragStartMouse;
        private Point _dragStartWin;

        // 纯软件 MP4 播放（含独立 waveOut 音轨同步）
        private SoftwareMp4Reader _mp4Reader;
        private WaveOutPlayer _waveOut;
        private TimeSpan _audioPos = TimeSpan.Zero;
        private Bitmap _frameBmp;
        private Timer _playTimer;
        private bool _isPlaying = true;
        private TimeSpan _totalDur = TimeSpan.Zero;
        private TimeSpan _currPos = TimeSpan.Zero;
        private bool _loadError = false;
        private readonly Stopwatch _playClock = new Stopwatch();
        private double _playBaseMs = 0;

        // GIF 播放
        private Image _gifImage;
        private MemoryStream _gifStream;
        private PictureBox _gifBox;

        // 状态与轻提示（独立真透明分层窗，居中显示且绝不被 GIF PictureBox 遮挡）
        private string _savedPath = null;
        private OverlayToastForm _toastForm;
        private Timer _toastTimer;
        private bool _cleaned = false;

        /// <summary>
        /// 参考 QQ 风格的真透明大圆角居中轻提示窗（WS_EX_LAYERED + UpdateLayeredWindow）。
        /// </summary>
        private sealed class OverlayToastForm : Form
        {
            private const byte AC_SRC_OVER = 0x00;
            private const byte AC_SRC_ALPHA = 0x01;
            private const int ULW_ALPHA = 0x00000002;

            [StructLayout(LayoutKind.Sequential)]
            private struct LPOINT { public int x; public int y; }
            [StructLayout(LayoutKind.Sequential)]
            private struct LSIZE { public int cx; public int cy; }
            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private struct BLENDFUNCTION
            {
                public byte BlendOp;
                public byte BlendFlags;
                public byte SourceConstantAlpha;
                public byte AlphaFormat;
            }

            [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
            private static extern bool UpdateLayeredWindow(
                IntPtr hwnd, IntPtr hdcDst, ref LPOINT pptDst, ref LSIZE psize,
                IntPtr hdcSrc, ref LPOINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

            private readonly float _s;
            private string _text = "";

            public OverlayToastForm(float s)
            {
                _s = s;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                Size = new Size(10, 10);
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                                | NativeMethods.WS_EX_TOOLWINDOW
                                | NativeMethods.WS_EX_NOACTIVATE
                                | NativeMethods.WS_EX_TRANSPARENT;
                    return cp;
                }
            }

            public void ShowAtCenter(Form owner, string text)
            {
                _text = text ?? "";
                if (string.IsNullOrEmpty(_text) || owner == null || owner.IsDisposed) return;

                float fontSize = 14.5f * _s;
                int w, h;
                RectangleF textBounds;
                using (FontFamily ff = new FontFamily("Microsoft YaHei UI"))
                using (StringFormat sf = StringFormat.GenericTypographic)
                using (GraphicsPath gp = new GraphicsPath())
                {
                    gp.AddString(_text, ff, (int)FontStyle.Regular, fontSize, PointF.Empty, sf);
                    textBounds = gp.GetBounds();
                    float padX = 22f * _s;
                    float padY = 17f * _s;
                    w = Math.Max((int)Math.Round(124f * _s), (int)Math.Ceiling(textBounds.Width + padX * 2f) + 2);
                    h = Math.Max((int)Math.Round(48f * _s), (int)Math.Ceiling(textBounds.Height + padY * 2f) + 2);
                }

                int x = owner.Left + (owner.Width - w) / 2;
                int y = owner.Top + (owner.Height - h) / 2;
                Bounds = new Rectangle(x, y, w, h);
                TopMost = owner.TopMost;
                if (!Visible) Show(owner);
                RenderLayered(w, h, fontSize, x, y);
            }

            public void Recenter(Form owner)
            {
                if (!Visible || owner == null || owner.IsDisposed) return;
                Location = new Point(owner.Left + (owner.Width - Width) / 2,
                                     owner.Top + (owner.Height - Height) / 2);
            }

            private void RenderLayered(int w, int h, float fontSize, int x, int y)
            {
                if (IsDisposed || !IsHandleCreated) return;
                using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

                        RectangleF rect = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
                        float radius = Math.Min(19f * _s, (h - 1f) * 0.42f);
                        using (GraphicsPath rp = IconHelper.RoundedRect(rect, radius))
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(204, 68, 66, 68)))
                        {
                            g.FillPath(bg, rp);
                        }

                        using (FontFamily ff = new FontFamily("Microsoft YaHei UI"))
                        using (StringFormat sf = StringFormat.GenericTypographic)
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.AddString(_text, ff, (int)FontStyle.Regular, fontSize, PointF.Empty, sf);
                            RectangleF gb = gp.GetBounds();
                            if (!gb.IsEmpty)
                            {
                                float tx = (w - gb.Width) / 2f - gb.X;
                                float ty = (h - gb.Height) / 2f - gb.Y;
                                using (Matrix m = new Matrix())
                                {
                                    m.Translate(tx, ty);
                                    gp.Transform(m);
                                }
                                using (SolidBrush fg = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
                                {
                                    g.FillPath(fg, gp);
                                }
                            }
                        }
                    }

                    IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
                    IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
                    IntPtr hBitmap = IntPtr.Zero;
                    IntPtr oldBitmap = IntPtr.Zero;
                    try
                    {
                        hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                        oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);
                        LSIZE size = new LSIZE { cx = w, cy = h };
                        LPOINT ptSrc = new LPOINT { x = 0, y = 0 };
                        LPOINT ptDst = new LPOINT { x = x, y = y };
                        BLENDFUNCTION blend = new BLENDFUNCTION
                        {
                            BlendOp = AC_SRC_OVER,
                            BlendFlags = 0,
                            SourceConstantAlpha = 255,
                            AlphaFormat = AC_SRC_ALPHA
                        };
                        UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
                    }
                    finally
                    {
                        if (screenDc != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                        if (hBitmap != IntPtr.Zero)
                        {
                            if (oldBitmap != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldBitmap);
                            NativeMethods.DeleteObject(hBitmap);
                        }
                        if (memDc != IntPtr.Zero) NativeMethods.DeleteDC(memDc);
                    }
                }
            }
        }

        public Action<string, RecordFormat> OnSaved;

        private static readonly Color BgColor = Color.FromArgb(34, 35, 39);
        private static readonly Color VideoBgColor = Color.FromArgb(18, 19, 22);
        private static readonly Color BorderColor = Color.FromArgb(56, 255, 255, 255);
        private static readonly Color QqBlue = Color.FromArgb(0, 120, 255);
        private static readonly Color QqBlueHover = Color.FromArgb(24, 138, 255);
        private static readonly Color BtnDarkBg = Color.FromArgb(48, 50, 56);
        private static readonly Color BtnDarkHover = Color.FromArgb(62, 65, 74);
        private static readonly Color TextMain = Color.FromArgb(240, 242, 246);
        private static readonly Color TextSub = Color.FromArgb(164, 170, 180);

        public RecordPreviewForm(string tempFilePath, RecordFormat format, int videoW, int videoH, int durationSec, Rectangle anchorScreenRect)
        {
            _tempFilePath = tempFilePath;
            _format = format;
            _videoW = Math.Max(16, videoW);
            _videoH = Math.Max(16, videoH);
            _durationSec = Math.Max(1, durationSec);
            _fileBytes = File.Exists(tempFilePath) ? new FileInfo(tempFilePath).Length : 0;

            _s = NativeMethods.GetSystemDpiScale();
            if (_s < 1.0f) _s = 1.0f;

            _fontTitle = new Font("Microsoft YaHei UI", 13f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontSub = new Font("Microsoft YaHei UI", 11f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontBtn = new Font("Microsoft YaHei UI", 12f * _s, FontStyle.Regular, GraphicsUnit.Pixel);

            Rectangle mon = Screen.FromRectangle(anchorScreenRect).WorkingArea;
            int headerH = Sc(44);
            int playBarH = (_format == RecordFormat.Mp4) ? Sc(32) : 0;
            int footerH = Sc(62);
            int sidePad = Sc(16);

            int maxViewW = Math.Min((int)(mon.Width * 0.72), Sc(860));
            int maxViewH = Math.Min((int)(mon.Height * 0.62), Sc(520));
            int minViewW = Sc(420);
            int minViewH = Sc(220);

            double scale = Math.Min(maxViewW / (double)_videoW, maxViewH / (double)_videoH);
            if (scale > 1.0) scale = Math.Min(1.5, scale);
            int viewW = Math.Max(minViewW, (int)Math.Round(_videoW * scale));
            int viewH = Math.Max(minViewH, (int)Math.Round(_videoH * scale));
            if (viewW > maxViewW) viewW = maxViewW;
            if (viewH > maxViewH) viewH = maxViewH;

            int winW = viewW + sidePad * 2;
            int winH = headerH + viewH + playBarH + footerH;
            int winX = mon.Left + (mon.Width - winW) / 2;
            int winY = mon.Top + (mon.Height - winH) / 2;

            SuspendLayout();
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(winX, winY, winW, winH);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;
            TopMost = true;
            BackColor = BgColor;
            Text = Lang.T("录屏预览 - 截图工具", "Recording Preview - Cool Snapshot");
            Icon = IconHelper.CreateAppIcon();
            ResumeLayout(false);

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);

            using (GraphicsPath rp = IconHelper.RoundedRect(new RectangleF(0, 0, Width, Height), Sc(10)))
            {
                Region = new Region(rp);
            }

            _closeRect = new Rectangle(Width - Sc(40), Sc(8), Sc(28), Sc(28));
            _videoArea = new Rectangle(sidePad, headerH, viewW, viewH);
            _playBarRect = (_format == RecordFormat.Mp4)
                ? new Rectangle(sidePad, _videoArea.Bottom + Sc(2), viewW, playBarH - Sc(4))
                : Rectangle.Empty;
            _playBtnRect = (!_playBarRect.IsEmpty)
                ? new Rectangle(_playBarRect.X + Sc(4), _playBarRect.Y + (_playBarRect.Height - Sc(22)) / 2, Sc(24), Sc(22))
                : Rectangle.Empty;
            _seekTrackRect = (!_playBarRect.IsEmpty)
                ? new Rectangle(_playBtnRect.Right + Sc(8), _playBarRect.Y + (_playBarRect.Height - Sc(14)) / 2,
                                Math.Max(40, _playBarRect.Width - Sc(126)), Sc(14))
                : Rectangle.Empty;

            int btnH = Sc(34);
            int btnY = Height - Sc(14) - btnH;
            int btnGap = Sc(14);
            int dlW = Sc(118);
            int cpW = Sc(108);
            int groupW = cpW + btnGap + dlW;
            int startX = (Width - groupW) / 2;
            _copyBtnRect = new Rectangle(startX, btnY, cpW, btnH);
            _downloadBtnRect = new Rectangle(_copyBtnRect.Right + btnGap, btnY, dlW, btnH);

            _toastTimer = new Timer();
            _toastTimer.Interval = 1600;
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                if (_toastForm != null && !_toastForm.IsDisposed) _toastForm.Hide();
            };

            InitPlayer();
        }

        private int Sc(float v) { return (int)Math.Round(v * _s); }

        private string FormatSize(long bytes)
        {
            if (bytes >= 1048576) return (bytes / 1048576.0).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes.ToString() + " B";
        }

        private void InitPlayer()
        {
            if (_format == RecordFormat.Gif)
            {
                try
                {
                    byte[] data = File.ReadAllBytes(_tempFilePath);
                    _gifStream = new MemoryStream(data);
                    _gifImage = Image.FromStream(_gifStream);
                    _gifBox = new PictureBox();
                    _gifBox.Bounds = _videoArea;
                    _gifBox.BackColor = VideoBgColor;
                    _gifBox.SizeMode = PictureBoxSizeMode.Zoom;
                    _gifBox.Image = _gifImage;
                    Controls.Add(_gifBox);
                }
                catch
                {
                    _loadError = true;
                }
                return;
            }

            try
            {
                _mp4Reader = new SoftwareMp4Reader(_tempFilePath);
                int fw = (_mp4Reader.Width > 0) ? _mp4Reader.Width : _videoW;
                int fh = (_mp4Reader.Height > 0) ? _mp4Reader.Height : _videoH;
                _frameBmp = new Bitmap(fw, fh, PixelFormat.Format32bppRgb);
                _totalDur = (_mp4Reader.Duration.TotalSeconds > 0.1)
                    ? _mp4Reader.Duration
                    : TimeSpan.FromSeconds(_durationSec);

                // 读取并立即显示首帧
                TimeSpan ts;
                bool eos;
                _mp4Reader.ReadNextFrame(_frameBmp, out ts, out eos);
                _currPos = ts;

                _playClock.Restart();
                _playBaseMs = 0;
                if (_mp4Reader.HasAudio)
                {
                    try { _waveOut = new WaveOutPlayer(_mp4Reader.AudioSampleRate, _mp4Reader.AudioChannels, 16); }
                    catch { _waveOut = null; }
                }

                _playTimer = new Timer();
                _playTimer.Interval = 16; // 高频检测 + 墙钟同步，确保 60fps 预览丝滑不偏慢
                _playTimer.Tick += delegate { AdvanceMp4Frame(); };
                _playTimer.Start();
            }
            catch
            {
                _loadError = true;
            }
        }

        private void PumpAudioTo(double targetMs)
        {
            if (_mp4Reader == null || _waveOut == null || !_mp4Reader.HasAudio || !_waveOut.IsOpen) return;
            double leadMs = targetMs + 160.0; // 提前缓冲 160ms 防断音
            for (int i = 0; i < 10 && _audioPos.TotalMilliseconds < leadMs; i++)
            {
                byte[] pcm; int n; TimeSpan ats; bool aeos;
                if (_mp4Reader.ReadNextAudio(out pcm, out n, out ats, out aeos))
                {
                    _waveOut.WritePcm(pcm, 0, n);
                    _audioPos = ats;
                }
                else
                {
                    break;
                }
            }
        }

        private void AdvanceMp4Frame()
        {
            if (_cleaned || !_isPlaying || _mp4Reader == null || _frameBmp == null) return;
            double targetMs = _playBaseMs + _playClock.Elapsed.TotalMilliseconds;
            PumpAudioTo(targetMs);
            if (_currPos.TotalMilliseconds > targetMs + 5.0) return;

            bool updated = false;
            bool eos = false;
            TimeSpan ts = _currPos;
            // 按墙钟追帧（单次最多追 4 帧，流畅支持 60fps MP4 预览）
            for (int i = 0; i < 4; i++)
            {
                if (_mp4Reader.ReadNextFrame(_frameBmp, out ts, out eos))
                {
                    _currPos = ts;
                    if (_currPos > _totalDur) _totalDur = _currPos;
                    updated = true;
                    if (_currPos.TotalMilliseconds >= targetMs - 3.0) break;
                }
                else
                {
                    break;
                }
            }

            if (updated)
            {
                Invalidate(_videoArea);
                if (!_playBarRect.IsEmpty) Invalidate(_playBarRect);
            }
            else if (eos)
            {
                // 循环播放
                _mp4Reader.Seek(TimeSpan.Zero);
                if (_waveOut != null) _waveOut.Reset();
                _audioPos = TimeSpan.Zero;
                _currPos = TimeSpan.Zero;
                _playBaseMs = 0;
                _playClock.Restart();
                if (_mp4Reader.ReadNextFrame(_frameBmp, out ts, out eos))
                {
                    Invalidate(_videoArea);
                }
                if (!_playBarRect.IsEmpty) Invalidate(_playBarRect);
            }
        }

        private void TogglePlayPause()
        {
            if (_mp4Reader == null || _cleaned) return;
            _isPlaying = !_isPlaying;
            if (_isPlaying)
            {
                _playBaseMs = _currPos.TotalMilliseconds;
                _playClock.Restart();
                if (_waveOut != null) _waveOut.Resume();
            }
            else
            {
                if (_waveOut != null) _waveOut.Pause();
            }
            if (!_playBarRect.IsEmpty) Invalidate(_playBarRect);
        }

        private void SeekAt(int mouseX)
        {
            if (_mp4Reader == null || _seekTrackRect.Width <= 0 || _totalDur.TotalMilliseconds <= 0) return;
            double ratio = (mouseX - _seekTrackRect.X) / (double)_seekTrackRect.Width;
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;
            TimeSpan target = TimeSpan.FromMilliseconds(_totalDur.TotalMilliseconds * ratio);
            if (_mp4Reader.Seek(target))
            {
                if (_waveOut != null) _waveOut.Reset();
                _audioPos = target;
                TimeSpan ts;
                bool eos;
                _mp4Reader.ReadNextFrame(_frameBmp, out ts, out eos);
                _currPos = target;
                _playBaseMs = target.TotalMilliseconds;
                _playClock.Restart();
                Invalidate(_videoArea);
                Invalidate(_playBarRect);
            }
        }

        private void ShowToast(string msg)
        {
            if (_cleaned || IsDisposed) return;
            if (_toastForm == null || _toastForm.IsDisposed)
            {
                _toastForm = new OverlayToastForm(_s);
            }
            _toastForm.ShowAtCenter(this, msg);
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void DoDownload()
        {
            bool prevTop = TopMost;
            TopMost = false;
            try
            {
                bool isMp4 = (_format == RecordFormat.Mp4);
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = isMp4 ? Lang.T("下载录屏 (MP4)", "Download Recording (MP4)") : Lang.T("下载录屏 (GIF)", "Download Recording (GIF)");
                    sfd.Filter = isMp4
                        ? Lang.T("MP4 视频 (*.mp4)|*.mp4", "MP4 Video (*.mp4)|*.mp4")
                        : Lang.T("GIF 动图 (*.gif)|*.gif", "GIF Animation (*.gif)|*.gif");
                    sfd.FileName = Lang.T("录屏_", "Record_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + (isMp4 ? ".mp4" : ".gif");
                    sfd.DefaultExt = isMp4 ? "mp4" : "gif";
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        try
                        {
                            File.Copy(_tempFilePath, sfd.FileName, true);
                            _savedPath = sfd.FileName;
                            ShowToast(Lang.T("已下载保存", "Saved successfully"));
                            if (OnSaved != null) OnSaved(sfd.FileName, _format);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(Lang.T("下载保存失败：\r\n", "Failed to save:\r\n") + ex.Message,
                                Lang.T("截图工具", "Cool Snapshot"),
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                }
            }
            finally
            {
                if (!IsDisposed) TopMost = prevTop;
            }
        }

        private void DoCopy()
        {
            try
            {
                string srcToCopy = _savedPath;
                if (string.IsNullOrEmpty(srcToCopy) || !File.Exists(srcToCopy))
                {
                    string cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnapShot", "clipboard_cache");
                    if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);
                    CleanupOldCache(cacheDir);
                    string ext = (_format == RecordFormat.Mp4) ? ".mp4" : ".gif";
                    srcToCopy = Path.Combine(cacheDir, Lang.T("录屏_", "Record_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ext);
                    File.Copy(_tempFilePath, srcToCopy, true);
                }

                StringCollection files = new StringCollection();
                files.Add(srcToCopy);
                Clipboard.SetFileDropList(files);
                ShowToast(Lang.T("已复制到剪贴板", "Copied to clipboard"));
            }
            catch (Exception ex)
            {
                ShowToast(Lang.T("复制失败: ", "Copy failed: ") + ex.Message);
            }
        }

        private static void CleanupOldCache(string dir)
        {
            try
            {
                DateTime cutoff = DateTime.Now.AddHours(-24);
                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    try { if (File.GetLastWriteTime(files[i]) < cutoff) File.Delete(files[i]); }
                    catch { }
                }
            }
            catch { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.Space && _format == RecordFormat.Mp4) TogglePlayPause();
            else if (e.Control && e.KeyCode == Keys.C) DoCopy();
            else if (e.Control && e.KeyCode == Keys.S) DoDownload();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_closeRect.Contains(e.Location)) { Close(); return; }
            if (_downloadBtnRect.Contains(e.Location)) { DoDownload(); return; }
            if (_copyBtnRect.Contains(e.Location)) { DoCopy(); return; }
            if (!_playBtnRect.IsEmpty && _playBtnRect.Contains(e.Location)) { TogglePlayPause(); return; }
            if (!_seekTrackRect.IsEmpty && _seekTrackRect.Contains(e.Location)) { SeekAt(e.X); return; }
            if (_format == RecordFormat.Mp4 && _videoArea.Contains(e.Location)) { TogglePlayPause(); return; }

            if (e.Y <= Sc(44))
            {
                _dragging = true;
                _dragStartMouse = Cursor.Position;
                _dragStartWin = Location;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(_dragStartWin.X + (cur.X - _dragStartMouse.X),
                                     _dragStartWin.Y + (cur.Y - _dragStartMouse.Y));
                if (_toastForm != null && !_toastForm.IsDisposed && _toastForm.Visible)
                {
                    _toastForm.Recenter(this);
                }
                return;
            }
            string prev = _hoverId;
            if (_closeRect.Contains(e.Location)) _hoverId = "close";
            else if (_downloadBtnRect.Contains(e.Location)) _hoverId = "dl";
            else if (_copyBtnRect.Contains(e.Location)) _hoverId = "cp";
            else if (!_playBtnRect.IsEmpty && _playBtnRect.Contains(e.Location)) _hoverId = "play";
            else if (!_seekTrackRect.IsEmpty && _seekTrackRect.Contains(e.Location)) _hoverId = "seek";
            else _hoverId = "";
            Cursor = string.IsNullOrEmpty(_hoverId) ? Cursors.Default : Cursors.Hand;
            if (prev != _hoverId) Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush bg = new SolidBrush(BgColor))
            {
                g.FillRectangle(bg, 0, 0, Width, Height);
            }

            // 顶部标题栏
            string title = (_format == RecordFormat.Mp4)
                ? Lang.T("录屏预览 (MP4)", "Preview (MP4)")
                : Lang.T("录屏预览 (GIF)", "Preview (GIF)");
            using (SolidBrush tb = new SolidBrush(TextMain))
            {
                g.DrawString(title, _fontTitle, tb, Sc(16), Sc(12));
            }
            SizeF tsz = g.MeasureString(title, _fontTitle);
            string meta = string.Format("{0} × {1}  ·  {2}", _videoW, _videoH, FormatSize(_fileBytes));
            using (SolidBrush mb = new SolidBrush(TextSub))
            {
                g.DrawString(meta, _fontSub, mb, Sc(26) + tsz.Width, Sc(14));
            }

            // 关闭按钮 ×
            if (_hoverId == "close")
            {
                using (GraphicsPath cp = IconHelper.RoundedRect(_closeRect, Sc(5)))
                using (SolidBrush cb = new SolidBrush(Color.FromArgb(220, 72, 78)))
                {
                    g.FillPath(cb, cp);
                }
            }
            using (Pen xp = new Pen(_hoverId == "close" ? Color.White : TextSub, Math.Max(1.6f, 1.6f * _s)))
            {
                xp.StartCap = LineCap.Round; xp.EndCap = LineCap.Round;
                float cx = _closeRect.X + _closeRect.Width / 2f;
                float cy = _closeRect.Y + _closeRect.Height / 2f;
                float r = Sc(5);
                g.DrawLine(xp, cx - r, cy - r, cx + r, cy + r);
                g.DrawLine(xp, cx + r, cy - r, cx - r, cy + r);
            }

            // 视频区背板与帧渲染
            using (SolidBrush vbg = new SolidBrush(VideoBgColor))
            {
                g.FillRectangle(vbg, _videoArea);
            }
            if (_format == RecordFormat.Mp4 && _frameBmp != null && !_loadError)
            {
                float ratio = Math.Min(_videoArea.Width / (float)_frameBmp.Width, _videoArea.Height / (float)_frameBmp.Height);
                int dw = Math.Max(1, (int)Math.Round(_frameBmp.Width * ratio));
                int dh = Math.Max(1, (int)Math.Round(_frameBmp.Height * ratio));
                int dx = _videoArea.X + (_videoArea.Width - dw) / 2;
                int dy = _videoArea.Y + (_videoArea.Height - dh) / 2;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(_frameBmp, new Rectangle(dx, dy, dw, dh));
            }
            else if (_loadError)
            {
                string errTxt = Lang.T("预览加载失败，仍可直接点击「下载」或「复制」使用", "Preview unavailable. You can still Download or Copy.");
                using (SolidBrush eb = new SolidBrush(TextSub))
                {
                    SizeF esz = g.MeasureString(errTxt, _fontSub);
                    g.DrawString(errTxt, _fontSub, eb,
                        _videoArea.X + (_videoArea.Width - esz.Width) / 2f,
                        _videoArea.Y + (_videoArea.Height - esz.Height) / 2f);
                }
            }

            // MP4 播放条与进度条
            if (!_playBarRect.IsEmpty)
            {
                float px = _playBtnRect.X + _playBtnRect.Width / 2f;
                float py = _playBtnRect.Y + _playBtnRect.Height / 2f;
                Color pc = (_hoverId == "play") ? Color.White : TextSub;
                using (SolidBrush pb = new SolidBrush(pc))
                {
                    if (_isPlaying)
                    {
                        float bw = Sc(2.8f), bh = Sc(10), bgap = Sc(3.5f);
                        g.FillRectangle(pb, px - bgap / 2f - bw, py - bh / 2f, bw, bh);
                        g.FillRectangle(pb, px + bgap / 2f, py - bh / 2f, bw, bh);
                    }
                    else
                    {
                        g.FillPolygon(pb, new PointF[]
                        {
                            new PointF(px - Sc(3.5f), py - Sc(5.5f)),
                            new PointF(px - Sc(3.5f), py + Sc(5.5f)),
                            new PointF(px + Sc(5.5f), py)
                        });
                    }
                }

                int th = Math.Max(3, Sc(4));
                RectangleF track = new RectangleF(_seekTrackRect.X, _seekTrackRect.Y + (_seekTrackRect.Height - th) / 2f,
                    _seekTrackRect.Width, th);
                using (GraphicsPath tp = IconHelper.RoundedRect(track, th / 2f))
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(62, 65, 74)))
                {
                    g.FillPath(tb, tp);
                }
                double pr = (_totalDur.TotalMilliseconds > 0)
                    ? Math.Max(0, Math.Min(1, _currPos.TotalMilliseconds / _totalDur.TotalMilliseconds))
                    : 0;
                if (pr > 0.001)
                {
                    RectangleF fill = new RectangleF(track.X, track.Y, Math.Max(th, (float)(track.Width * pr)), th);
                    using (GraphicsPath fp = IconHelper.RoundedRect(fill, th / 2f))
                    using (SolidBrush fb = new SolidBrush(QqBlue))
                    {
                        g.FillPath(fb, fp);
                    }
                }

                string curT = string.Format("{0:00}:{1:00}", (int)_currPos.TotalMinutes, _currPos.Seconds);
                TimeSpan showTot = (_totalDur.TotalSeconds > 0) ? _totalDur : TimeSpan.FromSeconds(_durationSec);
                string totT = string.Format("{0:00}:{1:00}", (int)showTot.TotalMinutes, showTot.Seconds);
                SizeF timeSz = g.MeasureString(curT + " / " + totT, _fontSub);
                using (SolidBrush tmb = new SolidBrush(TextSub))
                {
                    g.DrawString(curT + " / " + totT, _fontSub, tmb, _seekTrackRect.Right + Sc(10),
                        _playBarRect.Y + (_playBarRect.Height - timeSz.Height) / 2f + 0.5f);
                }
            }

            // 底部按钮：复制 & 下载
            DrawActionPill(g, _copyBtnRect, Lang.T("复制", "Copy"), false, _hoverId == "cp");
            DrawActionPill(g, _downloadBtnRect, Lang.T("下载", "Download"), true, _hoverId == "dl");

            using (Pen bd = new Pen(BorderColor, 1f))
            using (GraphicsPath bp = IconHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Sc(10)))
            {
                g.DrawPath(bd, bp);
            }
        }

        private void DrawActionPill(Graphics g, Rectangle rect, string text, bool primary, bool hover)
        {
            Color bg = primary ? (hover ? QqBlueHover : QqBlue) : (hover ? BtnDarkHover : BtnDarkBg);
            using (GraphicsPath gp = IconHelper.RoundedRect(rect, Sc(17)))
            using (SolidBrush b = new SolidBrush(bg))
            {
                g.FillPath(b, gp);
                if (!primary)
                {
                    using (Pen p = new Pen(Color.FromArgb(72, 255, 255, 255), 1f))
                    {
                        g.DrawPath(p, gp);
                    }
                }
            }
            SizeF sz = g.MeasureString(text, _fontBtn);
            float iconW = Sc(14);
            float gap = Sc(6);
            float startX = rect.X + (rect.Width - (iconW + gap + sz.Width)) / 2f;
            float cy = rect.Y + rect.Height / 2f;
            using (Pen ip = new Pen(Color.White, Math.Max(1.5f, 1.5f * _s)))
            {
                ip.StartCap = LineCap.Round; ip.EndCap = LineCap.Round; ip.LineJoin = LineJoin.Round;
                if (primary)
                {
                    float ix = startX + iconW / 2f;
                    g.DrawLine(ip, ix, cy - Sc(5.5f), ix, cy + Sc(2.5f));
                    g.DrawLine(ip, ix - Sc(3.5f), cy - Sc(0.8f), ix, cy + Sc(2.5f));
                    g.DrawLine(ip, ix + Sc(3.5f), cy - Sc(0.8f), ix, cy + Sc(2.5f));
                    g.DrawLine(ip, ix - Sc(5.5f), cy + Sc(5.5f), ix + Sc(5.5f), cy + Sc(5.5f));
                }
                else
                {
                    g.DrawRectangle(ip, startX + Sc(1.5f), cy - Sc(4.5f), Sc(7.5f), Sc(8.5f));
                    g.DrawLine(ip, startX + Sc(4.5f), cy - Sc(6.5f), startX + Sc(11.5f), cy - Sc(6.5f));
                    g.DrawLine(ip, startX + Sc(11.5f), cy - Sc(6.5f), startX + Sc(11.5f), cy + Sc(1.5f));
                }
            }
            using (SolidBrush fg = new SolidBrush(Color.White))
            {
                g.DrawString(text, _fontBtn, fg, startX + iconW + gap, rect.Y + (rect.Height - sz.Height) / 2f + 0.5f);
            }
        }

        private void ReleasePlayerAndTemp()
        {
            if (_cleaned) return;
            _cleaned = true;
            if (_playTimer != null) { _playTimer.Stop(); _playTimer.Dispose(); _playTimer = null; }
            if (_toastTimer != null) { _toastTimer.Stop(); _toastTimer.Dispose(); _toastTimer = null; }
            if (_toastForm != null) { if (!_toastForm.IsDisposed) _toastForm.Close(); _toastForm.Dispose(); _toastForm = null; }
            if (_waveOut != null) { _waveOut.Dispose(); _waveOut = null; }
            if (_mp4Reader != null) { _mp4Reader.Dispose(); _mp4Reader = null; }
            if (_frameBmp != null) { _frameBmp.Dispose(); _frameBmp = null; }
            if (_gifBox != null)
            {
                _gifBox.Image = null;
                Controls.Remove(_gifBox);
                _gifBox.Dispose();
                _gifBox = null;
            }
            if (_gifImage != null) { _gifImage.Dispose(); _gifImage = null; }
            if (_gifStream != null) { _gifStream.Dispose(); _gifStream = null; }

            try
            {
                if (!string.IsNullOrEmpty(_tempFilePath) && File.Exists(_tempFilePath))
                {
                    File.Delete(_tempFilePath);
                }
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            ReleasePlayerAndTemp();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleasePlayerAndTemp();
                if (_fontTitle != null) _fontTitle.Dispose();
                if (_fontSub != null) _fontSub.Dispose();
                if (_fontBtn != null) _fontBtn.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
