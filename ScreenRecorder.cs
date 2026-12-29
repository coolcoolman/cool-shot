using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SnapShot
{
    internal enum RecordFormat
    {
        Mp4 = 0,
        Gif = 1
    }

    internal enum RecordQuality
    {
        SD = 0,     // 标清
        HD = 1,     // 高清
        Ultra = 2   // 原画
    }

    internal enum CaptureTabMode
    {
        Screenshot = 0,
        Record = 1,
        LongCapture = 2
    }

    /// <summary>
    /// 零第三方依赖 Windows Media Foundation (mfplat + mfreadwrite) H.264/MP4 硬件加速编码器。
    /// </summary>
    internal sealed class Mp4SinkWriterEncoder : IDisposable
    {
        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_NOSOCKET = 0x1;

        private static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFVideoFormat_H264 = new Guid("34363248-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFAudioFormat_PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFAudioFormat_AAC = new Guid("00001610-0000-0010-8000-00AA00389B71");

        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        private static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        private static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        private static readonly Guid MF_MT_AAC_PAYLOAD_TYPE = new Guid("bfbfdb38-4c00-445e-8970-d33b8c04d572");
        private static readonly Guid MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION = new Guid("7632f0e6-9538-4d61-acda-ea29c8c14456");
        private static readonly Guid MF_MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        private static readonly Guid MF_MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        private static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid MF_MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        private static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid MF_MT_YUV_MATRIX = new Guid("3e23d450-2c75-4d25-a00e-b91670d12327");
        private static readonly Guid MF_MT_VIDEO_PRIMARIES = new Guid("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
        private static readonly Guid MF_MT_TRANSFER_FUNCTION = new Guid("5fb0fce9-be5c-4935-a811-ecdb56f108c8");
        private static readonly Guid MF_MT_VIDEO_NOMINAL_RANGE = new Guid("c21b8ee5-b956-4071-8daf-325edf5cab11");
        private static readonly Guid MF_MT_MPEG2_PROFILE = new Guid("ad76a80b-2d5c-4e0b-b1ae-643475e0c21f");
        private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");
        private static readonly Guid MF_SINK_WRITER_DISABLE_THROTTLING = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4e");

        private const int MFVideoInterlace_Progressive = 2;
        private const uint MFVideoTransferMatrix_BT709 = 1;
        private const uint MFVideoPrimaries_BT709 = 2;
        private const uint MFVideoTransFunc_709 = 5;
        private const uint MFNominalRange_0_255 = 1;
        private const uint MFNominalRange_16_235 = 2;
        private const uint eAVEncH264VProfile_Main = 77;

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(uint version, uint dwFlags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateSample(out IMFSample ppIMFSample);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IMFMediaBuffer ppBuffer);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSinkWriterFromURL(
            string pwszOutputURL,
            IntPtr pByteStream,
            IMFAttributes pAttributes,
            out IMFSinkWriter ppSinkWriter);

        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFAttributes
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
            void _GetBlob();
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
            void _GetUINT32();
            void _GetUINT64();
            void _GetDouble();
            void _GetGUID();
            void _GetStringLength();
            void _GetString();
            void _GetAllocatedString();
            void _GetBlobSize();
            void _GetBlob();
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
            void _GetBlob();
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
            [PreserveSig] int SetSampleTime(long hnsSampleTime);
            void _GetSampleDuration();
            [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
            void _GetBufferCount();
            void _GetBufferByIndex();
            void _ConvertToContiguousBuffer();
            [PreserveSig] int AddBuffer([In] IMFMediaBuffer pBuffer);
        }

        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSinkWriter
        {
            [PreserveSig] int AddStream([In] IMFMediaType pTargetMediaType, out uint pdwStreamIndex);
            [PreserveSig] int SetInputMediaType(uint dwStreamIndex, [In] IMFMediaType pInputMediaType, [In] IMFAttributes pEncodingParameters);
            [PreserveSig] int BeginWriting();
            [PreserveSig] int WriteSample(uint dwStreamIndex, [In] IMFSample pSample);
            [PreserveSig] int SendStreamTick(uint dwStreamIndex, long llTimestamp);
            [PreserveSig] int PlaceMarker(int eMarkerType, IntPtr pvContext);
            [PreserveSig] int NotifyEndOfSegment(uint dwStreamIndex);
            [PreserveSig] int Flush(uint dwStreamIndex);
            [PreserveSig] int DoFinalize();
        }

        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private readonly int _stride;
        private readonly long _frameDurationHns;
        private readonly object _writeLock = new object();
        private IMFSinkWriter _writer;
        private uint _streamIndex;
        private uint _audioStreamIndex;
        private bool _audioEnabled = false;
        private bool _mfStarted = false;
        private bool _finalized = false;
        private bool _hasSample = false;
        private bool _disposed = false;

        public int Width { get { return _width; } }
        public int Height { get { return _height; } }
        public int Fps { get { return _fps; } }
        public bool HasAudioTrack { get { return _audioEnabled; } }

        private static ulong Pack2UInt32(uint high, uint low)
        {
            return ((ulong)high << 32) | low;
        }

        private static void CheckHr(int hr, string op)
        {
            if (hr < 0)
            {
                throw new COMException(op + " failed (0x" + hr.ToString("X8") + ")", hr);
            }
        }

        public Mp4SinkWriterEncoder(string outputPath, int width, int height, int fps, int bitrate)
            : this(outputPath, width, height, fps, bitrate, false)
        {
        }

        public Mp4SinkWriterEncoder(string outputPath, int width, int height, int fps, int bitrate, bool enableAudio)
        {
            // H.264 要求宽高必须为偶数
            _width = Math.Max(16, width & ~1);
            _height = Math.Max(16, height & ~1);
            _fps = Math.Max(5, Math.Min(60, fps));
            _stride = _width * 4;
            _frameDurationHns = 10000000L / _fps;

            CheckHr(MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET), "MFStartup");
            _mfStarted = true;

            IMFAttributes attrs = null;
            IMFMediaType outType = null;
            IMFMediaType inType = null;
            try
            {
                // 关键修复：关闭硬编 MFT（避免部分 Intel 核显驱动 IntelControlLib.dll 在后台线程触发 ucrtbase 0xc0000409 闪退），
                // 统一使用 Windows 内置高稳定度软件 H.264 编码器，并关闭写入节流保证帧率流畅。
                Guid kHw = MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS;
                Guid kNoThrottle = MF_SINK_WRITER_DISABLE_THROTTLING;
                CheckHr(MFCreateAttributes(out attrs, 2), "MFCreateAttributes");
                attrs.SetUINT32(ref kHw, 0);
                attrs.SetUINT32(ref kNoThrottle, 1);

                CheckHr(MFCreateSinkWriterFromURL(outputPath, IntPtr.Zero, attrs, out _writer), "MFCreateSinkWriterFromURL");

                // 输出流：H.264
                CheckHr(MFCreateMediaType(out outType), "MFCreateMediaType(out)");
                Guid gMajor = MF_MT_MAJOR_TYPE;
                Guid gVideo = MFMediaType_Video;
                Guid gSub = MF_MT_SUBTYPE;
                Guid gH264 = MFVideoFormat_H264;
                Guid gBitrate = MF_MT_AVG_BITRATE;
                Guid gInterlace = MF_MT_INTERLACE_MODE;
                Guid gFrameSize = MF_MT_FRAME_SIZE;
                Guid gFrameRate = MF_MT_FRAME_RATE;
                Guid gPar = MF_MT_PIXEL_ASPECT_RATIO;
                Guid gMatrix = MF_MT_YUV_MATRIX;
                Guid gPrim = MF_MT_VIDEO_PRIMARIES;
                Guid gTrans = MF_MT_TRANSFER_FUNCTION;
                Guid gRange = MF_MT_VIDEO_NOMINAL_RANGE;
                Guid gProfile = MF_MT_MPEG2_PROFILE;

                CheckHr(outType.SetGUID(ref gMajor, ref gVideo), "SetGUID(major out)");
                CheckHr(outType.SetGUID(ref gSub, ref gH264), "SetGUID(h264)");
                CheckHr(outType.SetUINT32(ref gBitrate, (uint)Math.Max(500000, bitrate)), "SetUINT32(bitrate)");
                CheckHr(outType.SetUINT32(ref gInterlace, MFVideoInterlace_Progressive), "SetUINT32(interlace out)");
                CheckHr(outType.SetUINT64(ref gFrameSize, Pack2UInt32((uint)_width, (uint)_height)), "SetUINT64(frameSize out)");
                CheckHr(outType.SetUINT64(ref gFrameRate, Pack2UInt32((uint)_fps, 1)), "SetUINT64(frameRate out)");
                CheckHr(outType.SetUINT64(ref gPar, Pack2UInt32(1, 1)), "SetUINT64(par out)");
                // 明确写入 BT.709 + TV Range + H.264 Main Profile，避免浏览器/播放器按错色彩矩阵解码发粉/偏色
                outType.SetUINT32(ref gMatrix, MFVideoTransferMatrix_BT709);
                outType.SetUINT32(ref gPrim, MFVideoPrimaries_BT709);
                outType.SetUINT32(ref gTrans, MFVideoTransFunc_709);
                outType.SetUINT32(ref gRange, MFNominalRange_16_235);
                outType.SetUINT32(ref gProfile, eAVEncH264VProfile_Main);
                CheckHr(_writer.AddStream(outType, out _streamIndex), "AddStream");

                // 输入流：标准 Top-Down RGB32（与 ScreenRegionCapturer 直接输出一致，零翻转极速拷贝）
                CheckHr(MFCreateMediaType(out inType), "MFCreateMediaType(in)");
                Guid gRgb32 = MFVideoFormat_RGB32;
                Guid gStride = MF_MT_DEFAULT_STRIDE;

                CheckHr(inType.SetGUID(ref gMajor, ref gVideo), "SetGUID(major in)");
                CheckHr(inType.SetGUID(ref gSub, ref gRgb32), "SetGUID(rgb32)");
                CheckHr(inType.SetUINT32(ref gInterlace, MFVideoInterlace_Progressive), "SetUINT32(interlace in)");
                CheckHr(inType.SetUINT64(ref gFrameSize, Pack2UInt32((uint)_width, (uint)_height)), "SetUINT64(frameSize in)");
                CheckHr(inType.SetUINT64(ref gFrameRate, Pack2UInt32((uint)_fps, 1)), "SetUINT64(frameRate in)");
                CheckHr(inType.SetUINT64(ref gPar, Pack2UInt32(1, 1)), "SetUINT64(par in)");
                CheckHr(inType.SetUINT32(ref gStride, (uint)_stride), "SetUINT32(stride in)");
                inType.SetUINT32(ref gPrim, MFVideoPrimaries_BT709);
                inType.SetUINT32(ref gTrans, MFVideoTransFunc_709);
                inType.SetUINT32(ref gRange, MFNominalRange_0_255);
                CheckHr(_writer.SetInputMediaType(_streamIndex, inType, null), "SetInputMediaType");

                // 可选添加 AAC 立体声音轨（48kHz / 160kbps），若当前系统不支持则优雅降级为纯画面
                if (enableAudio)
                {
                    IMFMediaType aOut = null;
                    IMFMediaType aIn = null;
                    try
                    {
                        if (MFCreateMediaType(out aOut) == 0 && MFCreateMediaType(out aIn) == 0)
                        {
                            Guid gAud = MFMediaType_Audio;
                            Guid gAac = MFAudioFormat_AAC;
                            Guid gPcm = MFAudioFormat_PCM;
                            Guid gCh = MF_MT_AUDIO_NUM_CHANNELS;
                            Guid gRate = MF_MT_AUDIO_SAMPLES_PER_SECOND;
                            Guid gBits = MF_MT_AUDIO_BITS_PER_SAMPLE;
                            Guid gAlign = MF_MT_AUDIO_BLOCK_ALIGNMENT;
                            Guid gAvgBytes = MF_MT_AUDIO_AVG_BYTES_PER_SECOND;
                            Guid gPayload = MF_MT_AAC_PAYLOAD_TYPE;
                            Guid gAacProf = MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION;

                            uint sr = (uint)WasapiAudioSource.TargetSampleRate;
                            uint ch = (uint)WasapiAudioSource.TargetChannels;

                            aOut.SetGUID(ref gMajor, ref gAud);
                            aOut.SetGUID(ref gSub, ref gAac);
                            aOut.SetUINT32(ref gBits, 16);
                            aOut.SetUINT32(ref gCh, ch);
                            aOut.SetUINT32(ref gRate, sr);
                            aOut.SetUINT32(ref gAvgBytes, 20000); // 160 kbps AAC-LC
                            aOut.SetUINT32(ref gPayload, 0);     // raw AAC for MP4 container
                            aOut.SetUINT32(ref gAacProf, 0x29);  // AAC-LC Level 2

                            uint aIdx;
                            if (_writer.AddStream(aOut, out aIdx) == 0)
                            {
                                aIn.SetGUID(ref gMajor, ref gAud);
                                aIn.SetGUID(ref gSub, ref gPcm);
                                aIn.SetUINT32(ref gBits, 16);
                                aIn.SetUINT32(ref gCh, ch);
                                aIn.SetUINT32(ref gRate, sr);
                                aIn.SetUINT32(ref gAlign, ch * 2);
                                aIn.SetUINT32(ref gAvgBytes, sr * ch * 2);
                                CheckHr(_writer.SetInputMediaType(aIdx, aIn, null), "SetInputMediaType(audio)");
                                _audioStreamIndex = aIdx;
                                _audioEnabled = true;
                            }
                        }
                    }
                    catch
                    {
                        _audioEnabled = false;
                    }
                    finally
                    {
                        if (aIn != null) Marshal.ReleaseComObject(aIn);
                        if (aOut != null) Marshal.ReleaseComObject(aOut);
                    }
                }

                CheckHr(_writer.BeginWriting(), "BeginWriting");
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                if (inType != null) Marshal.ReleaseComObject(inType);
                if (outType != null) Marshal.ReleaseComObject(outType);
                if (attrs != null) Marshal.ReleaseComObject(attrs);
            }
        }

        /// <summary>
        /// 零托管拷贝：直接从非托管 Top-Down RGB32 指针写入 Media Foundation 编码缓冲（省掉每帧 16MB 二次拷贝）。
        /// </summary>
        public void WriteFrameFromPtr(IntPtr srcPtr, int srcStride, long timestampHns, long durationHns)
        {
            if (_disposed || _finalized || _writer == null || srcPtr == IntPtr.Zero) return;
            uint bufLen = (uint)(_stride * _height);
            IMFMediaBuffer buf = null;
            IMFSample sample = null;
            try
            {
                CheckHr(MFCreateMemoryBuffer(bufLen, out buf), "MFCreateMemoryBuffer");
                IntPtr pData;
                uint maxLen, curLen;
                CheckHr(buf.Lock(out pData, out maxLen, out curLen), "buf.Lock");
                try
                {
                    int copyLen = Math.Min(_stride, srcStride);
                    if (copyLen == _stride && srcStride == _stride)
                    {
                        NativeMethods.RtlMoveMemory(pData, srcPtr, new UIntPtr(bufLen));
                    }
                    else
                    {
                        for (int y = 0; y < _height; y++)
                        {
                            NativeMethods.RtlMoveMemory(IntPtr.Add(pData, y * _stride), IntPtr.Add(srcPtr, y * srcStride), new UIntPtr((uint)copyLen));
                        }
                    }
                }
                finally
                {
                    buf.Unlock();
                }
                CheckHr(buf.SetCurrentLength(bufLen), "SetCurrentLength");

                CheckHr(MFCreateSample(out sample), "MFCreateSample");
                CheckHr(sample.AddBuffer(buf), "AddBuffer");
                CheckHr(sample.SetSampleTime(timestampHns), "SetSampleTime");
                CheckHr(sample.SetSampleDuration(durationHns > 0 ? durationHns : _frameDurationHns), "SetSampleDuration");
                CheckHr(_writer.WriteSample(_streamIndex, sample), "WriteSample");
                _hasSample = true;
            }
            finally
            {
                if (sample != null) Marshal.ReleaseComObject(sample);
                if (buf != null) Marshal.ReleaseComObject(buf);
            }
        }

        /// <summary>
        /// 写入一帧 Top-Down RGB32 原始像素（保留给数组调用场景，单次极速拷贝）。
        /// </summary>
        public void WriteFrameTopDown(byte[] srcBgrx, int srcStride, long timestampHns, long durationHns)
        {
            if (_disposed || _finalized || _writer == null) return;
            uint bufLen = (uint)(_stride * _height);
            IMFMediaBuffer buf = null;
            IMFSample sample = null;
            try
            {
                CheckHr(MFCreateMemoryBuffer(bufLen, out buf), "MFCreateMemoryBuffer");
                IntPtr pData;
                uint maxLen, curLen;
                CheckHr(buf.Lock(out pData, out maxLen, out curLen), "buf.Lock");
                try
                {
                    int copyLen = Math.Min(_stride, srcStride);
                    if (copyLen == _stride && srcStride == _stride)
                    {
                        // Media Foundation 软件 RGB32 -> H.264 转换器直接按 Top-Down 读取，无需翻转，单次拷贝极速完成！
                        Marshal.Copy(srcBgrx, 0, pData, (int)bufLen);
                    }
                    else
                    {
                        for (int y = 0; y < _height; y++)
                        {
                            Marshal.Copy(srcBgrx, y * srcStride, IntPtr.Add(pData, y * _stride), copyLen);
                        }
                    }
                }
                finally
                {
                    buf.Unlock();
                }
                CheckHr(buf.SetCurrentLength(bufLen), "SetCurrentLength");

                CheckHr(MFCreateSample(out sample), "MFCreateSample");
                CheckHr(sample.AddBuffer(buf), "AddBuffer");
                CheckHr(sample.SetSampleTime(timestampHns), "SetSampleTime");
                CheckHr(sample.SetSampleDuration(durationHns > 0 ? durationHns : _frameDurationHns), "SetSampleDuration");
                lock (_writeLock)
                {
                    if (_disposed || _finalized || _writer == null) return;
                    CheckHr(_writer.WriteSample(_streamIndex, sample), "WriteSample");
                    _hasSample = true;
                }
            }
            finally
            {
                if (sample != null) Marshal.ReleaseComObject(sample);
                if (buf != null) Marshal.ReleaseComObject(buf);
            }
        }

        public void WriteAudioPcm16(byte[] pcm16, int byteCount, long timestampHns, long durationHns)
        {
            if (!_audioEnabled || _disposed || _finalized || _writer == null || pcm16 == null || byteCount <= 0) return;
            IMFMediaBuffer buf = null;
            IMFSample sample = null;
            try
            {
                if (MFCreateMemoryBuffer((uint)byteCount, out buf) < 0) return;
                IntPtr pData;
                uint maxLen, curLen;
                if (buf.Lock(out pData, out maxLen, out curLen) < 0) return;
                try
                {
                    Marshal.Copy(pcm16, 0, pData, byteCount);
                }
                finally
                {
                    buf.Unlock();
                }
                buf.SetCurrentLength((uint)byteCount);
                if (MFCreateSample(out sample) < 0) return;
                sample.AddBuffer(buf);
                sample.SetSampleTime(timestampHns);
                sample.SetSampleDuration(Math.Max(10000L, durationHns));
                lock (_writeLock)
                {
                    if (_disposed || _finalized || _writer == null) return;
                    _writer.WriteSample(_audioStreamIndex, sample);
                }
            }
            catch { }
            finally
            {
                if (sample != null) Marshal.ReleaseComObject(sample);
                if (buf != null) Marshal.ReleaseComObject(buf);
            }
        }

        public void FinalizeFile()
        {
            lock (_writeLock)
            {
                if (_disposed || _finalized || _writer == null) return;
                _finalized = true;
                if (_hasSample)
                {
                    _writer.DoFinalize();
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_writer != null)
            {
                try
                {
                    if (!_finalized)
                    {
                        _finalized = true;
                        if (_hasSample) _writer.DoFinalize();
                    }
                }
                catch { }
                Marshal.ReleaseComObject(_writer);
                _writer = null;
            }
            if (_mfStarted)
            {
                try { MFShutdown(); } catch { }
                _mfStarted = false;
            }
        }
    }

    /// <summary>
    /// 零第三方依赖高质量 GIF89a 动画编码器：
    /// 自适应 256 色加权 Median Cut 调色板（支持 Global + 按需 Local Color Table）
    /// + Redmean 感知色差懒加载 LUT + 双线性缩放 + 温和误差扩散抖动 + 开放寻址哈希 LZW + 帧间差异裁剪。
    /// </summary>
    internal sealed class AnimatedGifEncoder : IDisposable
    {
        private readonly Stream _out;
        private readonly int _width;
        private readonly int _height;
        // 严格分离 Global Color Table（永不修改）与 Local Color Table（按帧独立），
        // 彻底杜绝 Local Color Table 覆盖全局表导致后续 packed=0x00 帧索引错乱变色！
        private readonly byte[] _globalPalette;  // 256 * 3 RGB（第 0 帧写入文件头后永久只读）
        private int _globalPaletteSize = 256;
        private readonly short[] _globalLookup;  // 32*32*32 -> global palette index
        private readonly byte[] _localPalette;   // 256 * 3 RGB（仅用于 hasLocalTable=true 的单帧）
        private readonly short[] _localLookup;   // 32*32*32 -> local palette index
        private byte[] _prevRgb;         // 上一帧缩放后的 24bpp RGB（用于差异检测）
        private byte[] _curRgb;          // 当前帧缩放后的 24bpp RGB（复用缓冲区）
        private int[] _errCurR, _errCurG, _errCurB;
        private int[] _errNxtR, _errNxtG, _errNxtB;
        private readonly int[] _htKey = new int[8192];
        private readonly int[] _htVal = new int[8192];
        private readonly byte[] _lzwBlock = new byte[255];
        private bool _headerWritten = false;
        private bool _disposed = false;

        // 延迟帧状态：用于合并完全静止的连续帧，零多余像素、零闪色、大幅减小体积
        private bool _hasPendingFrame = false;
        private int _pendingLx, _pendingLy, _pendingFw, _pendingFh;
        private int _pendingDelayCs;
        private bool _pendingHasLocal;
        private byte[] _pendingLocalPal;
        private byte[] _pendingPixels;

        // 15-bit 直方图工作缓冲（复用，避免频繁分配大数组）
        private readonly int[] _histCount = new int[32768];
        private readonly long[] _histR = new long[32768];
        private readonly long[] _histG = new long[32768];
        private readonly long[] _histB = new long[32768];
        private readonly int[] _bins = new int[32768];
        private readonly int[] _sortKeys = new int[32768];

        private struct ColorBox
        {
            public int Start;
            public int End; // exclusive
            public int MinR, MaxR, MinG, MaxG, MinB, MaxB;
            public int Count;
            public int WeightedSpan;
        }

        public AnimatedGifEncoder(string outputPath, int width, int height)
        {
            _width = Math.Max(1, width);
            _height = Math.Max(1, height);
            _out = new BufferedStream(new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None), 65536);
            int px = _width * _height;
            _curRgb = new byte[px * 3];
            _prevRgb = new byte[px * 3];
            _globalPalette = new byte[256 * 3];
            _globalLookup = new short[32768];
            _localPalette = new byte[256 * 3];
            _localLookup = new short[32768];
            _errCurR = new int[_width + 2];
            _errCurG = new int[_width + 2];
            _errCurB = new int[_width + 2];
            _errNxtR = new int[_width + 2];
            _errNxtG = new int[_width + 2];
            _errNxtB = new int[_width + 2];
        }

        private void WriteHeaderWithPalette(byte[] palette)
        {
            if (_headerWritten) return;
            _headerWritten = true;
            // GIF89a
            _out.Write(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, 0, 6);
            // Logical Screen Descriptor
            WriteUInt16(_width);
            WriteUInt16(_height);
            // Global Color Table Flag=1, Color Res=7, Sort=0, Size=7 (256 colors) -> 0xF7
            _out.WriteByte(0xF7);
            _out.WriteByte(0x00); // background color index
            _out.WriteByte(0x00); // pixel aspect ratio
            _out.Write(palette, 0, 768);

            // NETSCAPE2.0 无限循环扩展块
            byte[] netscape = new byte[]
            {
                0x21, 0xFF, 0x0B,
                0x4E, 0x45, 0x54, 0x53, 0x43, 0x41, 0x50, 0x45, 0x32, 0x2E, 0x30,
                0x03, 0x01, 0x00, 0x00, 0x00
            };
            _out.Write(netscape, 0, netscape.Length);
        }

        /// <summary>
        /// 将源 BGRX 帧高质量缩放到目标 24bpp RGB：
        /// 同尺寸直拷；缩小倍率 &gt; 1.5× 使用盒式区域平均降采样（保文字清晰度/防闪烁）；否则使用双线性滤波。
        /// </summary>
        private void ResampleToRgb(byte[] bgrx, int srcW, int srcH, int srcStride)
        {
            if (srcW == _width && srcH == _height)
            {
                for (int y = 0; y < _height; y++)
                {
                    int si = y * srcStride;
                    int di = y * _width * 3;
                    for (int x = 0; x < _width; x++)
                    {
                        _curRgb[di] = bgrx[si + 2];     // R
                        _curRgb[di + 1] = bgrx[si + 1]; // G
                        _curRgb[di + 2] = bgrx[si];     // B
                        si += 4;
                        di += 3;
                    }
                }
                return;
            }

            double scaleX = srcW / (double)_width;
            double scaleY = srcH / (double)_height;

            // 大幅缩小（如 2560x1600 -> 640/960）使用真·盒式区域平均滤波，彻底消除文字发虚、细线断续与图标锯齿
            if (scaleX > 1.5 || scaleY > 1.5)
            {
                for (int y = 0; y < _height; y++)
                {
                    int y0 = (int)(y * scaleY);
                    int y1 = (int)Math.Ceiling((y + 1) * scaleY);
                    if (y0 >= srcH) y0 = srcH - 1;
                    if (y1 <= y0) y1 = y0 + 1;
                    if (y1 > srcH) y1 = srcH;
                    int di = y * _width * 3;

                    for (int x = 0; x < _width; x++)
                    {
                        int x0 = (int)(x * scaleX);
                        int x1 = (int)Math.Ceiling((x + 1) * scaleX);
                        if (x0 >= srcW) x0 = srcW - 1;
                        if (x1 <= x0) x1 = x0 + 1;
                        if (x1 > srcW) x1 = srcW;

                        int yStep = (y1 - y0 > 2) ? 2 : 1;
                        int xStep = (x1 - x0 > 2) ? 2 : 1;
                        int sr = 0, sg = 0, sb = 0, cnt = 0;
                        for (int sy = y0; sy < y1; sy += yStep)
                        {
                            int si = sy * srcStride + x0 * 4;
                            int xInc = xStep * 4;
                            for (int sx = x0; sx < x1; sx += xStep)
                            {
                                sr += bgrx[si + 2];
                                sg += bgrx[si + 1];
                                sb += bgrx[si];
                                si += xInc;
                                cnt++;
                            }
                        }
                        int half = cnt >> 1;
                        _curRgb[di]     = (byte)((sr + half) / cnt);
                        _curRgb[di + 1] = (byte)((sg + half) / cnt);
                        _curRgb[di + 2] = (byte)((sb + half) / cnt);
                        di += 3;
                    }
                }
                return;
            }

            // 轻度缩放使用双线性滤波（16.16 定点小数）
            for (int y = 0; y < _height; y++)
            {
                double fy = (y + 0.5) * scaleY - 0.5;
                if (fy < 0) fy = 0;
                int y0 = (int)fy;
                if (y0 >= srcH) y0 = srcH - 1;
                int y1 = (y0 + 1 < srcH) ? y0 + 1 : y0;
                int wy = (int)Math.Round((fy - y0) * 256.0);
                int iwy = 256 - wy;
                int row0 = y0 * srcStride;
                int row1 = y1 * srcStride;
                int di = y * _width * 3;

                for (int x = 0; x < _width; x++)
                {
                    double fx = (x + 0.5) * scaleX - 0.5;
                    if (fx < 0) fx = 0;
                    int x0 = (int)fx;
                    if (x0 >= srcW) x0 = srcW - 1;
                    int x1 = (x0 + 1 < srcW) ? x0 + 1 : x0;
                    int wx = (int)Math.Round((fx - x0) * 256.0);
                    int iwx = 256 - wx;

                    int p00 = row0 + x0 * 4;
                    int p10 = row0 + x1 * 4;
                    int p01 = row1 + x0 * 4;
                    int p11 = row1 + x1 * 4;

                    int w00 = iwx * iwy;
                    int w10 = wx * iwy;
                    int w01 = iwx * wy;
                    int w11 = wx * wy;

                    _curRgb[di]     = (byte)((bgrx[p00 + 2] * w00 + bgrx[p10 + 2] * w10 + bgrx[p01 + 2] * w01 + bgrx[p11 + 2] * w11 + 32768) >> 16);
                    _curRgb[di + 1] = (byte)((bgrx[p00 + 1] * w00 + bgrx[p10 + 1] * w10 + bgrx[p01 + 1] * w01 + bgrx[p11 + 1] * w11 + 32768) >> 16);
                    _curRgb[di + 2] = (byte)((bgrx[p00]     * w00 + bgrx[p10]     * w10 + bgrx[p01]     * w01 + bgrx[p11]     * w11 + 32768) >> 16);
                    di += 3;
                }
            }
        }

        private static int RedmeanDist(int r, int g, int b, int pr, int pg, int pb)
        {
            int rMean = (r + pr) >> 1;
            int dr = r - pr;
            int dg = g - pg;
            int db = b - pb;
            return (((512 + rMean) * dr * dr) >> 8) + 4 * dg * dg + (((767 - rMean) * db * db) >> 8);
        }

        private static int FindNearestColor(int r, int g, int b, byte[] palette, short[] lookup, int palCount)
        {
            if (r < 0) r = 0; else if (r > 255) r = 255;
            if (g < 0) g = 0; else if (g > 255) g = 255;
            if (b < 0) b = 0; else if (b > 255) b = 255;

            int key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
            int cached = lookup[key];
            if (cached >= 0) return cached;

            int best = 0;
            int bestDist = int.MaxValue;
            for (int p = 0; p < palCount; p++)
            {
                int pi = p * 3;
                int d = RedmeanDist(r, g, b, palette[pi], palette[pi + 1], palette[pi + 2]);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                    if (d == 0) break;
                }
            }
            lookup[key] = (short)best;
            return best;
        }

        private static int FindNearestExact(int r, int g, int b, byte[] palette, short[] lookup, int palCount)
        {
            if (r < 0) r = 0; else if (r > 255) r = 255;
            if (g < 0) g = 0; else if (g > 255) g = 255;
            if (b < 0) b = 0; else if (b > 255) b = 255;

            // 先检查懒缓存的近似色；仅当误差较大时再全量精准比对，兼顾速度与肤色渐变精度
            int key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
            int cached = lookup[key];
            if (cached >= 0)
            {
                int ci = cached * 3;
                if (RedmeanDist(r, g, b, palette[ci], palette[ci + 1], palette[ci + 2]) <= 48)
                    return cached;
            }

            int best = 0;
            int bestDist = int.MaxValue;
            for (int p = 0; p < palCount; p++)
            {
                int pi = p * 3;
                int d = RedmeanDist(r, g, b, palette[pi], palette[pi + 1], palette[pi + 2]);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                    if (d == 0) break;
                }
            }
            if (cached < 0) lookup[key] = (short)best;
            return best;
        }

        private ColorBox BuildBox(int[] bins, int start, int end)
        {
            ColorBox box = new ColorBox();
            box.Start = start;
            box.End = end;
            int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
            int total = 0;
            for (int i = start; i < end; i++)
            {
                int k = bins[i];
                int c = _histCount[k];
                total += c;
                int r = (int)((_histR[k] + (c >> 1)) / c);
                int g = (int)((_histG[k] + (c >> 1)) / c);
                int b = (int)((_histB[k] + (c >> 1)) / c);
                if (r < minR) minR = r;
                if (r > maxR) maxR = r;
                if (g < minG) minG = g;
                if (g > maxG) maxG = g;
                if (b < minB) minB = b;
                if (b > maxB) maxB = b;
            }
            box.MinR = minR; box.MaxR = maxR;
            box.MinG = minG; box.MaxG = maxG;
            box.MinB = minB; box.MaxB = maxB;
            box.Count = total;
            int sr = (maxR - minR) * 3;
            int sg = (maxG - minG) * 4;
            int sb = (maxB - minB) * 2;
            box.WeightedSpan = Math.Max(sr, Math.Max(sg, sb));
            return box;
        }

        /// <summary>
        /// 基于指定矩形区域的真实 RGB 像素构建高质量 256 色自适应调色板（改良加权 Median Cut）。
        /// </summary>
        private int BuildAdaptivePalette(int lx, int ly, int fw, int fh, byte[] outPalette)
        {
            Array.Clear(_histCount, 0, 32768);
            Array.Clear(_histR, 0, 32768);
            Array.Clear(_histG, 0, 32768);
            Array.Clear(_histB, 0, 32768);

            int area = fw * fh;
            int step = (area > 1000000) ? 4 : (area > 500000 ? 3 : (area > 150000 ? 2 : 1));

            for (int y = ly; y < ly + fh; y += step)
            {
                int row = (y * _width + lx) * 3;
                for (int x = 0; x < fw; x += step)
                {
                    int si = row + x * 3;
                    int r = _curRgb[si];
                    int g = _curRgb[si + 1];
                    int b = _curRgb[si + 2];
                    int k = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
                    _histCount[k]++;
                    _histR[k] += r;
                    _histG[k] += g;
                    _histB[k] += b;
                }
            }

            // 收集所有非空颜色桶
            int unique = 0;
            for (int k = 0; k < 32768; k++)
            {
                if (_histCount[k] > 0) unique++;
            }
            if (unique == 0)
            {
                Array.Clear(outPalette, 0, 768);
                return 1;
            }

            int bi = 0;
            for (int k = 0; k < 32768; k++)
            {
                if (_histCount[k] > 0) _bins[bi++] = k;
            }
            int[] bins = _bins;

            // 颜色种类 <= 256 时直接无损写入真实均值调色板！
            if (unique <= 256)
            {
                for (int i = 0; i < unique; i++)
                {
                    int k = bins[i];
                    int c = _histCount[k];
                    outPalette[i * 3]     = (byte)((_histR[k] + (c >> 1)) / c);
                    outPalette[i * 3 + 1] = (byte)((_histG[k] + (c >> 1)) / c);
                    outPalette[i * 3 + 2] = (byte)((_histB[k] + (c >> 1)) / c);
                }
                for (int i = unique; i < 256; i++)
                {
                    outPalette[i * 3] = 0;
                    outPalette[i * 3 + 1] = 0;
                    outPalette[i * 3 + 2] = 0;
                }
                return unique;
            }

            // 混合加权 Median Cut：前 192 色偏重占比×跨度（保大面积渐变和肤色平滑），
            // 后 64 色偏重跨度（保面积很小但鲜艳的红点/图标/文字高光）
            ColorBox[] boxes = new ColorBox[256];
            int boxCount = 1;
            boxes[0] = BuildBox(bins, 0, unique);

            while (boxCount < 256)
            {
                int bestIdx = -1;
                double bestScore = -1.0;
                bool favorSpan = (boxCount >= 192);

                for (int i = 0; i < boxCount; i++)
                {
                    if (boxes[i].End - boxes[i].Start <= 1 || boxes[i].WeightedSpan <= 0) continue;
                    double score = favorSpan
                        ? boxes[i].WeightedSpan * Math.Sqrt(Math.Sqrt(boxes[i].Count))
                        : boxes[i].WeightedSpan * Math.Sqrt(boxes[i].Count);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestIdx = i;
                    }
                }
                if (bestIdx < 0) break;

                ColorBox box = boxes[bestIdx];
                int sr = (box.MaxR - box.MinR) * 3;
                int sg = (box.MaxG - box.MinG) * 4;
                int sb = (box.MaxB - box.MinB) * 2;

                int channel = (sg >= sr && sg >= sb) ? 1 : (sr >= sb ? 0 : 2);
                int len = box.End - box.Start;
                for (int i = box.Start; i < box.End; i++)
                {
                    int k = bins[i];
                    int c = _histCount[k];
                    long sum = (channel == 0) ? _histR[k] : (channel == 1 ? _histG[k] : _histB[k]);
                    _sortKeys[i] = (int)((sum + (c >> 1)) / c);
                }
                Array.Sort(_sortKeys, bins, box.Start, len);

                // 按累积像素数量的中位点切分
                int half = box.Count >> 1;
                int acc = 0;
                int split = box.Start + 1;
                for (int i = box.Start; i < box.End - 1; i++)
                {
                    acc += _histCount[bins[i]];
                    split = i + 1;
                    if (acc >= half) break;
                }
                if (split <= box.Start) split = box.Start + 1;
                if (split >= box.End) split = box.End - 1;

                boxes[bestIdx] = BuildBox(bins, box.Start, split);
                boxes[boxCount] = BuildBox(bins, split, box.End);
                boxCount++;
            }

            for (int i = 0; i < boxCount; i++)
            {
                long sr = 0, sg = 0, sb = 0, sc = 0;
                for (int j = boxes[i].Start; j < boxes[i].End; j++)
                {
                    int k = bins[j];
                    sr += _histR[k];
                    sg += _histG[k];
                    sb += _histB[k];
                    sc += _histCount[k];
                }
                if (sc > 0)
                {
                    outPalette[i * 3]     = (byte)((sr + (sc >> 1)) / sc);
                    outPalette[i * 3 + 1] = (byte)((sg + (sc >> 1)) / sc);
                    outPalette[i * 3 + 2] = (byte)((sb + (sc >> 1)) / sc);
                }
            }
            for (int i = boxCount; i < 256; i++)
            {
                outPalette[i * 3] = 0;
                outPalette[i * 3 + 1] = 0;
                outPalette[i * 3 + 2] = 0;
            }
            return boxCount;
        }

        private bool NeedsLocalPalette(int lx, int ly, int fw, int fh)
        {
            int strideY = Math.Max(1, fh / 36);
            int strideX = Math.Max(1, fw / 42);
            long totalErr = 0;
            int samples = 0;
            int badSamples = 0;
            for (int y = ly; y < ly + fh; y += strideY)
            {
                int row = (y * _width + lx) * 3;
                for (int x = 0; x < fw; x += strideX)
                {
                    int si = row + x * 3;
                    int r = _curRgb[si];
                    int g = _curRgb[si + 1];
                    int b = _curRgb[si + 2];
                    int p = FindNearestColor(r, g, b, _globalPalette, _globalLookup, _globalPaletteSize);
                    int pi = p * 3;
                    int d = RedmeanDist(r, g, b, _globalPalette[pi], _globalPalette[pi + 1], _globalPalette[pi + 2]);
                    totalErr += d;
                    if (d > 650) badSamples++;
                    samples++;
                }
            }
            if (samples == 0) return false;
            double avgErr = totalErr / (double)samples;
            double badRatio = badSamples / (double)samples;
            return avgErr > 160.0 || badRatio > 0.03;
        }

        /// <summary>
        /// 将指定矩形区域映射为调色板索引（采用温和 62.5% Floyd-Steinberg 误差扩散，消除渐变色阶且保持文字纯净无噪点）。
        /// </summary>
        private byte[] QuantizeRectWithDither(int lx, int ly, int fw, int fh, byte[] palette, short[] lookup, int palCount)
        {
            byte[] sub = new byte[fw * fh];
            Array.Clear(_errCurR, 0, fw + 2);
            Array.Clear(_errCurG, 0, fw + 2);
            Array.Clear(_errCurB, 0, fw + 2);

            for (int y = 0; y < fh; y++)
            {
                Array.Clear(_errNxtR, 0, fw + 2);
                Array.Clear(_errNxtG, 0, fw + 2);
                Array.Clear(_errNxtB, 0, fw + 2);

                int rowSrc = ((ly + y) * _width + lx) * 3;
                int rowDst = y * fw;

                // 蛇形扫描（偶数行左→右，奇数行右→左），显著减少斜向蠕虫纹
                bool rtl = ((y & 1) == 1);
                int xStart = rtl ? (fw - 1) : 0;
                int xEnd = rtl ? -1 : fw;
                int xStep = rtl ? -1 : 1;

                for (int x = xStart; x != xEnd; x += xStep)
                {
                    int si = rowSrc + x * 3;
                    int origR = _curRgb[si];
                    int origG = _curRgb[si + 1];
                    int origB = _curRgb[si + 2];

                    int ex = x + 1;
                    int r = origR + (_errCurR[ex] >> 4);
                    int g = origG + (_errCurG[ex] >> 4);
                    int b = origB + (_errCurB[ex] >> 4);

                    // 使用 O(1) 15-bit 懒缓存查表（彻底消灭视频帧逐像素暴力遍历 256 色的严重性能黑洞！）
                    int idx = FindNearestColor(r, g, b, palette, lookup, palCount);
                    sub[rowDst + x] = (byte)idx;

                    int pi = idx * 3;
                    int pr = palette[pi];
                    int pg = palette[pi + 1];
                    int pb = palette[pi + 2];

                    // 极速 Sierra-Lite 3-tap 误差扩散（纯位移运算，兼顾平滑渐变与高帧率视频录制！）
                    int er = origR - pr;
                    int eg = origG - pg;
                    int eb = origB - pb;
                    int rawDist = er * er + eg * eg + eb * eb;
                    if (rawDist > 16 && rawDist < 4800)
                    {
                        if (er > 48) er = 48; else if (er < -48) er = -48;
                        if (eg > 48) eg = 48; else if (eg < -48) eg = -48;
                        if (eb > 48) eb = 48; else if (eb < -48) eb = -48;
                        // 缩放至约 62.5% 强度并复用 >> 4 读取（right: +5, down-left: +2, down: +3）
                        int nx = ex + xStep;
                        int px = ex - xStep;
                        _errCurR[nx] += er * 5; _errCurG[nx] += eg * 5; _errCurB[nx] += eb * 5;
                        _errNxtR[px] += er * 2; _errNxtG[px] += eg * 2; _errNxtB[px] += eb * 2;
                        _errNxtR[ex] += er * 3; _errNxtG[ex] += eg * 3; _errNxtB[ex] += eb * 3;
                    }
                }

                // 交换行误差缓冲
                int[] tr = _errCurR; _errCurR = _errNxtR; _errNxtR = tr;
                int[] tg = _errCurG; _errCurG = _errNxtG; _errNxtG = tg;
                int[] tb = _errCurB; _errCurB = _errNxtB; _errNxtB = tb;
            }
            return sub;
        }

        private void FlushPendingFrame()
        {
            if (!_hasPendingFrame) return;
            _hasPendingFrame = false;
            WriteFrameBlock(_pendingLx, _pendingLy, _pendingFw, _pendingFh,
                _pendingDelayCs, _pendingHasLocal, _pendingLocalPal, _pendingPixels);
            _pendingLocalPal = null;
            _pendingPixels = null;
        }

        public void AddFrame(byte[] bgrx, int srcW, int srcH, int srcStride, int delayCs)
        {
            if (_disposed) return;

            ResampleToRgb(bgrx, srcW, srcH, srcStride);
            int clampedDelay = Math.Max(2, delayCs);

            bool isFirstFrame = !_headerWritten;
            int lx = 0, ly = 0, fw = _width, fh = _height;
            bool useLocalPalette = false;

            if (!isFirstFrame)
            {
                // 按真实 RGB 像素计算帧间差异边界盒（过滤 ±1 轻微噪点）
                int minX = _width, minY = _height, maxX = -1, maxY = -1;
                for (int y = 0; y < _height; y++)
                {
                    int row = y * _width * 3;
                    for (int x = 0; x < _width; x++)
                    {
                        int i = row + x * 3;
                        if (Math.Abs(_curRgb[i] - _prevRgb[i]) > 1 ||
                            Math.Abs(_curRgb[i + 1] - _prevRgb[i + 1]) > 1 ||
                            Math.Abs(_curRgb[i + 2] - _prevRgb[i + 2]) > 1)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
                if (maxX < minX)
                {
                    // 完全静止帧：直接把时长累加到上一帧，零多余像素、零闪色、更小体积！
                    if (_hasPendingFrame)
                    {
                        _pendingDelayCs += clampedDelay;
                    }
                    return;
                }
                lx = minX; ly = minY;
                fw = maxX - minX + 1;
                fh = maxY - minY + 1;

                // 严格基于只读 _globalPalette 评估误差；偏色明显时为该差异区域生成独立 Local Color Table
                useLocalPalette = NeedsLocalPalette(lx, ly, fw, fh);
            }

            // 先冲刷上一帧
            FlushPendingFrame();

            byte[] subPixels;
            byte[] localPalCopy = null;
            if (isFirstFrame)
            {
                _globalPaletteSize = BuildAdaptivePalette(0, 0, _width, _height, _globalPalette);
                for (int i = 0; i < 32768; i++) _globalLookup[i] = -1;
                WriteHeaderWithPalette(_globalPalette);
                subPixels = QuantizeRectWithDither(0, 0, _width, _height, _globalPalette, _globalLookup, _globalPaletteSize);
            }
            else if (useLocalPalette)
            {
                int localCount = BuildAdaptivePalette(lx, ly, fw, fh, _localPalette);
                for (int i = 0; i < 32768; i++) _localLookup[i] = -1;
                subPixels = QuantizeRectWithDither(lx, ly, fw, fh, _localPalette, _localLookup, localCount);
                localPalCopy = new byte[768];
                Buffer.BlockCopy(_localPalette, 0, localPalCopy, 0, 768);
            }
            else
            {
                // 严格查只读 _globalPalette + _globalLookup（与 packed=0x00 永远 100% 匹配！）
                subPixels = QuantizeRectWithDither(lx, ly, fw, fh, _globalPalette, _globalLookup, _globalPaletteSize);
            }

            _hasPendingFrame = true;
            _pendingLx = lx;
            _pendingLy = ly;
            _pendingFw = fw;
            _pendingFh = fh;
            _pendingDelayCs = clampedDelay;
            _pendingHasLocal = useLocalPalette;
            _pendingLocalPal = localPalCopy;
            _pendingPixels = subPixels;

            // 交换前后帧缓冲，零内存分配
            byte[] tmp = _prevRgb;
            _prevRgb = _curRgb;
            _curRgb = tmp;
        }

        private void WriteFrameBlock(int lx, int ly, int fw, int fh, int delayCs, bool hasLocalTable, byte[] localPalette, byte[] subPixels)
        {
            // Graphic Control Extension
            _out.WriteByte(0x21);
            _out.WriteByte(0xF9);
            _out.WriteByte(0x04);
            _out.WriteByte(0x04); // disposal method = 1 (leave in place), no transparency
            WriteUInt16(Math.Max(2, delayCs));
            _out.WriteByte(0x00);
            _out.WriteByte(0x00);

            // Image Descriptor
            _out.WriteByte(0x2C);
            WriteUInt16(lx);
            WriteUInt16(ly);
            WriteUInt16(fw);
            WriteUInt16(fh);
            if (hasLocalTable && localPalette != null)
            {
                _out.WriteByte(0x87); // Local Color Table Flag=1, Size=7 (256 colors)
                _out.Write(localPalette, 0, 768);
            }
            else
            {
                _out.WriteByte(0x00); // use global color table
            }

            WriteLzwData(subPixels, 8);
        }

        private void WriteLzwData(byte[] pixels, int minCodeSize)
        {
            _out.WriteByte((byte)minCodeSize);
            int clearCode = 1 << minCodeSize;
            int eofCode = clearCode + 1;
            int codeSize = minCodeSize + 1;
            int nextCode = eofCode + 1;
            int maxCode = (1 << codeSize);

            // 复用开放寻址哈希表 (8192)，远快于 Dictionary，零装箱零 GC！
            const int hashSize = 8192;
            const int hashMask = hashSize - 1;
            for (int i = 0; i < hashSize; i++) _htKey[i] = -1;

            int bitBuf = 0;
            int bitCnt = 0;
            int blockLen = 0;

            Action<int> emit = delegate(int code)
            {
                bitBuf |= (code << bitCnt);
                bitCnt += codeSize;
                while (bitCnt >= 8)
                {
                    _lzwBlock[blockLen++] = (byte)(bitBuf & 0xFF);
                    bitBuf >>= 8;
                    bitCnt -= 8;
                    if (blockLen == 255)
                    {
                        _out.WriteByte(255);
                        _out.Write(_lzwBlock, 0, 255);
                        blockLen = 0;
                    }
                }
            };

            emit(clearCode);
            if (pixels.Length > 0)
            {
                int prefix = pixels[0];
                for (int i = 1; i < pixels.Length; i++)
                {
                    int k = pixels[i];
                    int key = (prefix << 8) | k;
                    int slot = ((prefix << 5) ^ (k << 2) ^ key) & hashMask;
                    bool found = false;
                    while (_htKey[slot] != -1)
                    {
                        if (_htKey[slot] == key)
                        {
                            prefix = _htVal[slot];
                            found = true;
                            break;
                        }
                        slot = (slot + 1) & hashMask;
                    }
                    if (!found)
                    {
                        emit(prefix);
                        if (nextCode < 4096)
                        {
                            _htKey[slot] = key;
                            _htVal[slot] = nextCode++;
                            if (nextCode > maxCode && codeSize < 12)
                            {
                                codeSize++;
                                maxCode = 1 << codeSize;
                            }
                        }
                        else
                        {
                            emit(clearCode);
                            for (int h = 0; h < hashSize; h++) _htKey[h] = -1;
                            codeSize = minCodeSize + 1;
                            nextCode = eofCode + 1;
                            maxCode = 1 << codeSize;
                        }
                        prefix = k;
                    }
                }
                emit(prefix);
            }
            emit(eofCode);

            if (bitCnt > 0)
            {
                _lzwBlock[blockLen++] = (byte)(bitBuf & 0xFF);
            }
            if (blockLen > 0)
            {
                _out.WriteByte((byte)blockLen);
                _out.Write(_lzwBlock, 0, blockLen);
            }
            _out.WriteByte(0x00); // block terminator
        }

        private void WriteUInt16(int v)
        {
            _out.WriteByte((byte)(v & 0xFF));
            _out.WriteByte((byte)((v >> 8) & 0xFF));
        }

        public void FinalizeFile()
        {
            if (_disposed) return;
            FlushPendingFrame();
            if (!_headerWritten) WriteHeaderWithPalette(_globalPalette);
            _out.WriteByte(0x3B); // GIF trailer
            _out.Flush();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                FlushPendingFrame();
                if (_headerWritten)
                {
                    _out.WriteByte(0x3B);
                    _out.Flush();
                }
            }
            catch { }
            _out.Dispose();
        }
    }

    /// <summary>
    /// QQNT 风格录屏会话：4 条反截屏蓝色边框 + 底部深色悬浮控制栏（红点计时 / 暂停 / 取消 / 停止保存）。
    /// </summary>
    internal class ScreenRecordSession : IDisposable
    {
        private class BorderBarForm : Form
        {
            public BorderBarForm(Rectangle bounds)
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                TopMost = true;
                ShowInTaskbar = false;
                BackColor = Color.FromArgb(0, 153, 255);
                Enabled = false;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); }
                catch { }
            }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT;
                    return cp;
                }
            }
        }

        private class RecordHudForm : Form
        {
            private readonly float _s;
            private readonly RecordFormat _format;
            private readonly Font _font;
            private readonly Font _fontSmall;
            private bool _paused = false;
            private bool _saving = false;
            private int _elapsedSec = 0;
            private bool _dotOn = true;
            private string _hoverId = "";
            private bool _dragging = false;
            private Point _dragStartMouse;
            private Point _dragStartWin;

            private Rectangle _btnPause;
            private Rectangle _btnCancel;
            private Rectangle _btnStop;

            public Action OnTogglePause;
            public Action OnCancel;
            public Action OnStop;

            public RecordHudForm(Rectangle selRect, Rectangle monBounds, float s, RecordFormat format)
            {
                _s = s;
                _format = format;
                _font = new Font("Segoe UI", 12.5f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
                _fontSmall = new Font("Microsoft YaHei UI", 10.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);

                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                BackColor = Color.FromArgb(32, 33, 37);

                int h = (int)Math.Round(40 * _s);
                int w = (int)Math.Round(276 * _s);
                int x = selRect.Right - w;
                if (x < monBounds.Left + 8) x = monBounds.Left + 8;
                if (x + w > monBounds.Right - 8) x = monBounds.Right - w - 8;
                int y = selRect.Bottom + (int)Math.Round(10 * _s);
                if (y + h > monBounds.Bottom - 8)
                {
                    if (selRect.Top - h - 10 >= monBounds.Top + 8) y = selRect.Top - h - (int)Math.Round(10 * _s);
                    else y = monBounds.Bottom - h - (int)Math.Round(14 * _s);
                }

                Bounds = new Rectangle(x, y, w, h);
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0, 0, w, h), 8 * _s))
                {
                    Region = new Region(gp);
                }

                int btnH = (int)Math.Round(28 * _s);
                int btnY = (h - btnH) / 2;
                int stopW = (int)Math.Round(66 * _s);
                int iconW = (int)Math.Round(30 * _s);
                int pad = (int)Math.Round(8 * _s);
                int gap = (int)Math.Round(6 * _s);

                _btnStop = new Rectangle(w - pad - stopW, btnY, stopW, btnH);
                _btnCancel = new Rectangle(_btnStop.Left - gap - iconW, btnY, iconW, btnH);
                _btnPause = new Rectangle(_btnCancel.Left - gap - iconW, btnY, iconW, btnH);
            }

            public void UpdateStatus(int sec, bool paused, bool dotOn)
            {
                _elapsedSec = sec;
                _paused = paused;
                _dotOn = dotOn;
                Invalidate();
            }

            public void SetSaving(bool saving)
            {
                _saving = saving;
                Invalidate();
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); }
                catch { }
            }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                    return cp;
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (_saving || e.Button != MouseButtons.Left) return;
                if (_btnStop.Contains(e.Location)) { if (OnStop != null) OnStop(); return; }
                if (_btnCancel.Contains(e.Location)) { if (OnCancel != null) OnCancel(); return; }
                if (_btnPause.Contains(e.Location)) { if (OnTogglePause != null) OnTogglePause(); return; }
                _dragging = true;
                _dragStartMouse = Cursor.Position;
                _dragStartWin = Location;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_dragging)
                {
                    Point cur = Cursor.Position;
                    Location = new Point(_dragStartWin.X + (cur.X - _dragStartMouse.X),
                                         _dragStartWin.Y + (cur.Y - _dragStartMouse.Y));
                    return;
                }
                string prev = _hoverId;
                if (_saving) _hoverId = "";
                else if (_btnStop.Contains(e.Location)) _hoverId = "stop";
                else if (_btnCancel.Contains(e.Location)) _hoverId = "cancel";
                else if (_btnPause.Contains(e.Location)) _hoverId = "pause";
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

                using (Pen bd = new Pen(Color.FromArgb(46, 255, 255, 255), 1f))
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 8 * _s))
                {
                    g.DrawPath(bd, gp);
                }

                if (_saving)
                {
                    string st = Lang.T("正在保存 ", "Saving ") + (_format == RecordFormat.Mp4 ? "MP4..." : "GIF...");
                    using (SolidBrush fg = new SolidBrush(Color.White))
                    {
                        SizeF sz = g.MeasureString(st, _fontSmall);
                        g.DrawString(st, _fontSmall, fg, (Width - sz.Width) / 2f, (Height - sz.Height) / 2f + 0.5f);
                    }
                    return;
                }

                // 红点 + 时间
                float dotD = 9 * _s;
                float dotX = 12 * _s;
                float dotY = (Height - dotD) / 2f;
                Color dotColor = _paused
                    ? Color.FromArgb(245, 166, 35)
                    : (_dotOn ? Color.FromArgb(242, 72, 78) : Color.FromArgb(95, 45, 48));
                using (SolidBrush db = new SolidBrush(dotColor))
                {
                    g.FillEllipse(db, dotX, dotY, dotD, dotD);
                }

                string timeTxt = string.Format("{0:00}:{1:00}", _elapsedSec / 60, _elapsedSec % 60);
                using (SolidBrush tb = new SolidBrush(Color.White))
                {
                    SizeF tsz = g.MeasureString(timeTxt, _font);
                    g.DrawString(timeTxt, _font, tb, dotX + dotD + 7 * _s, (Height - tsz.Height) / 2f);
                }

                // 格式徽章
                string fmtTxt = (_format == RecordFormat.Mp4) ? "MP4" : "GIF";
                RectangleF fmtR = new RectangleF(dotX + dotD + 56 * _s, (Height - 19 * _s) / 2f, 34 * _s, 19 * _s);
                using (GraphicsPath fp = IconHelper.RoundedRect(fmtR, 4 * _s))
                using (SolidBrush fb = new SolidBrush(Color.FromArgb(52, 54, 60)))
                using (SolidBrush ff = new SolidBrush(Color.FromArgb(196, 202, 212)))
                {
                    g.FillPath(fb, fp);
                    SizeF fsz = g.MeasureString(fmtTxt, _fontSmall);
                    g.DrawString(fmtTxt, _fontSmall, ff,
                        fmtR.X + (fmtR.Width - fsz.Width) / 2f,
                        fmtR.Y + (fmtR.Height - fsz.Height) / 2f + 0.5f);
                }

                // 暂停 / 继续按钮
                DrawIconPill(g, _btnPause, _hoverId == "pause");
                float pcx = _btnPause.X + _btnPause.Width / 2f;
                float pcy = _btnPause.Y + _btnPause.Height / 2f;
                if (_paused)
                {
                    PointF[] tri = new PointF[]
                    {
                        new PointF(pcx - 3.5f * _s, pcy - 5.5f * _s),
                        new PointF(pcx - 3.5f * _s, pcy + 5.5f * _s),
                        new PointF(pcx + 5.5f * _s, pcy)
                    };
                    g.FillPolygon(Brushes.White, tri);
                }
                else
                {
                    float bw = 3 * _s, bh = 11 * _s, bg = 3.5f * _s;
                    g.FillRectangle(Brushes.White, pcx - bg / 2f - bw, pcy - bh / 2f, bw, bh);
                    g.FillRectangle(Brushes.White, pcx + bg / 2f, pcy - bh / 2f, bw, bh);
                }

                // 取消按钮 ×
                DrawIconPill(g, _btnCancel, _hoverId == "cancel");
                using (Pen xp = new Pen(Color.FromArgb(220, 224, 232), Math.Max(1.6f, 1.6f * _s)))
                {
                    xp.StartCap = LineCap.Round; xp.EndCap = LineCap.Round;
                    float cx = _btnCancel.X + _btnCancel.Width / 2f;
                    float cy = _btnCancel.Y + _btnCancel.Height / 2f;
                    float r = 4.6f * _s;
                    g.DrawLine(xp, cx - r, cy - r, cx + r, cy + r);
                    g.DrawLine(xp, cx + r, cy - r, cx - r, cy + r);
                }

                // 停止保存按钮
                Color stopBg = (_hoverId == "stop") ? Color.FromArgb(255, 86, 92) : Color.FromArgb(236, 65, 72);
                using (GraphicsPath sp = IconHelper.RoundedRect(_btnStop, 14 * _s))
                using (SolidBrush sb = new SolidBrush(stopBg))
                {
                    g.FillPath(sb, sp);
                }
                string stopTxt = Lang.T("停止", "Stop");
                using (SolidBrush sf = new SolidBrush(Color.White))
                {
                    SizeF ssz = g.MeasureString(stopTxt, _fontSmall);
                    float sq = 7.5f * _s;
                    float total = sq + 5 * _s + ssz.Width;
                    float sx = _btnStop.X + (_btnStop.Width - total) / 2f;
                    g.FillRectangle(Brushes.White, sx, _btnStop.Y + (_btnStop.Height - sq) / 2f, sq, sq);
                    g.DrawString(stopTxt, _fontSmall, sf, sx + sq + 5 * _s, _btnStop.Y + (_btnStop.Height - ssz.Height) / 2f + 0.5f);
                }
            }

            private void DrawIconPill(Graphics g, Rectangle r, bool hover)
            {
                if (!hover) return;
                using (GraphicsPath hp = IconHelper.RoundedRect(r, 6 * _s))
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(38, 255, 255, 255)))
                {
                    g.FillPath(hb, hp);
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    if (_font != null) _font.Dispose();
                    if (_fontSmall != null) _fontSmall.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// 1:1 复刻 QQ 极简半透明纯黑正圆倒计时（WS_EX_LAYERED + UpdateLayeredWindow 逐像素真透明，零毛边）。
        /// 实测 QQ 基准参数：直径 120dp（150% DPI 下 180px），纯黑半透明遮罩 ~61% 不透明度，居中常规体纯白数字 3→2→1。
        /// </summary>
        private class CountdownForm : Form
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
            private readonly int _winSize;
            private readonly float _circleDiameter;
            private readonly float _fontSize;
            private int _number = 3;
            private int _renderedNumber = -1;

            public CountdownForm(Rectangle captureRect, float s)
            {
                _s = s;
                _circleDiameter = 120f * _s;
                _winSize = (int)Math.Ceiling(_circleDiameter) + 4;
                // 实测 QQ 150% DPI 下圆直径 180px，数字 '3' 墨迹高度 70px（约占直径 39%）
                _fontSize = 64.5f * _s;

                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(captureRect.Left + (captureRect.Width - _winSize) / 2,
                                       captureRect.Top + (captureRect.Height - _winSize) / 2,
                                       _winSize, _winSize);
                TopMost = true;
                ShowInTaskbar = false;
            }

            public void UpdateCountdown(int num, float progress)
            {
                _number = num;
                if (IsHandleCreated && _number != _renderedNumber)
                {
                    RenderLayered();
                }
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); }
                catch { }
                RenderLayered();
            }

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

            private void RenderLayered()
            {
                if (IsDisposed || !IsHandleCreated) return;
                _renderedNumber = _number;

                using (Bitmap bmp = new Bitmap(_winSize, _winSize, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

                        float offset = (_winSize - _circleDiameter) / 2f;
                        RectangleF circle = new RectangleF(offset, offset, _circleDiameter, _circleDiameter);

                        // 纯黑半透明正圆（alpha ≈ 178/255 ≈ 70%，贴合 QQ 实测透光率）
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(178, 0, 0, 0)))
                        {
                            g.FillEllipse(bg, circle);
                        }

                        // 使用 GraphicsPath 精确计算数字真实墨迹边界，完美几何居中（消除字体上下行高偏移）
                        using (FontFamily ff = new FontFamily("Segoe UI"))
                        using (StringFormat sf = StringFormat.GenericTypographic)
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            string txt = _number.ToString();
                            gp.AddString(txt, ff, (int)FontStyle.Regular, _fontSize, PointF.Empty, sf);
                            RectangleF gb = gp.GetBounds();
                            if (!gb.IsEmpty)
                            {
                                float tx = (_winSize - gb.Width) / 2f - gb.X;
                                float ty = (_winSize - gb.Height) / 2f - gb.Y;
                                using (Matrix m = new Matrix())
                                {
                                    m.Translate(tx, ty);
                                    gp.Transform(m);
                                }
                                using (SolidBrush fg = new SolidBrush(Color.FromArgb(228, 255, 255, 255)))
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
                        LSIZE size = new LSIZE { cx = _winSize, cy = _winSize };
                        LPOINT pointSrc = new LPOINT { x = 0, y = 0 };
                        LPOINT topPos = new LPOINT { x = Left, y = Top };
                        BLENDFUNCTION blend = new BLENDFUNCTION
                        {
                            BlendOp = AC_SRC_OVER,
                            BlendFlags = 0,
                            SourceConstantAlpha = 255,
                            AlphaFormat = AC_SRC_ALPHA
                        };
                        UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, memDc, ref pointSrc, 0, ref blend, ULW_ALPHA);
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

        private readonly Rectangle _captureRect;
        private readonly RecordFormat _format;
        private readonly RecordQuality _quality;
        private readonly float _s;
        private readonly string _tempPath;
        private readonly List<BorderBarForm> _borders = new List<BorderBarForm>();
        private readonly RecordHudForm _hud;
        private CountdownForm _countdownForm;
        private System.Windows.Forms.Timer _countdownTimer;
        private readonly System.Windows.Forms.Timer _uiTimer;
        private bool _inCountdown = true;
        private readonly Stopwatch _countdownClock = new Stopwatch();
        private bool _enableCountdown = true;
        private bool _enableSystemAudio = true;
        private bool _enableMicAudio = false;

        private Thread _worker;
        private volatile bool _stopRequested = false;
        private volatile bool _cancelRequested = false;
        private volatile bool _paused = false;
        private volatile bool _disposed = false;
        private int _elapsedSec = 0;
        private bool _dotOn = true;
        private string _workerError = null;
        private int _framesWritten = 0;

        public Action<string, RecordFormat> OnCompleted;
        public Action OnClosed;

        public void SetEnableCountdown(bool enable)
        {
            _enableCountdown = enable;
        }

        public void SetAudioOptions(bool systemAudio, bool micAudio)
        {
            _enableSystemAudio = systemAudio;
            _enableMicAudio = micAudio;
        }

        public ScreenRecordSession(Rectangle screenRect, RecordFormat format, RecordQuality quality)
        {
            // MP4 要求宽高偶数，统一对齐确保边框与画面严格一致
            int w = Math.Max(16, screenRect.Width & ~1);
            int h = Math.Max(16, screenRect.Height & ~1);
            _captureRect = new Rectangle(screenRect.X, screenRect.Y, w, h);
            _format = format;
            _quality = quality;
            _s = NativeMethods.GetSystemDpiScale();
            if (_s < 1.0f) _s = 1.0f;

            string ext = (format == RecordFormat.Mp4) ? ".mp4" : ".gif";
            _tempPath = Path.Combine(Path.GetTempPath(), "cool_snapshot_rec_" + Guid.NewGuid().ToString("N") + ext);

            int bw = Math.Max(2, (int)Math.Round(2 * _s));
            int gapOut = Math.Max(2, (int)Math.Round(2 * _s));
            _borders.Add(new BorderBarForm(new Rectangle(_captureRect.Left - bw - gapOut, _captureRect.Top - bw - gapOut, _captureRect.Width + (bw + gapOut) * 2, bw)));
            _borders.Add(new BorderBarForm(new Rectangle(_captureRect.Left - bw - gapOut, _captureRect.Bottom + gapOut, _captureRect.Width + (bw + gapOut) * 2, bw)));
            _borders.Add(new BorderBarForm(new Rectangle(_captureRect.Left - bw - gapOut, _captureRect.Top - gapOut, bw, _captureRect.Height + gapOut * 2)));
            _borders.Add(new BorderBarForm(new Rectangle(_captureRect.Right + gapOut, _captureRect.Top - gapOut, bw, _captureRect.Height + gapOut * 2)));

            Rectangle mon = Screen.FromRectangle(_captureRect).Bounds;
            _hud = new RecordHudForm(_captureRect, mon, _s, format);
            _hud.OnTogglePause = delegate { _paused = !_paused; _hud.UpdateStatus(_elapsedSec, _paused, true); };
            _hud.OnCancel = delegate { CancelRecording(); };
            _hud.OnStop = delegate { StopAndSave(); };

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 500;
            int halfTick = 0;
            _uiTimer.Tick += delegate
            {
                if (_disposed) return;
                _dotOn = !_dotOn;
                if (!_paused)
                {
                    halfTick++;
                    if (halfTick >= 2)
                    {
                        halfTick = 0;
                        _elapsedSec++;
                    }
                }
                _hud.UpdateStatus(_elapsedSec, _paused, _dotOn);
            };
        }

        public void Start()
        {
            for (int i = 0; i < _borders.Count; i++) _borders[i].Show();
            _hud.Show();

            if (!_enableCountdown)
            {
                BeginActualRecording();
                return;
            }

            _inCountdown = true;
            _countdownForm = new CountdownForm(_captureRect, _s);
            _countdownForm.UpdateCountdown(3, 0f);
            _countdownForm.Show();
            _countdownClock.Reset();
            _countdownClock.Start();

            _countdownTimer = new System.Windows.Forms.Timer();
            _countdownTimer.Interval = 20;
            _countdownTimer.Tick += delegate
            {
                if (_disposed || _cancelRequested || _stopRequested)
                {
                    StopCountdownUi();
                    return;
                }
                double elapsedMs = _countdownClock.Elapsed.TotalMilliseconds;
                if (elapsedMs >= 3000.0)
                {
                    StopCountdownUi();
                    BeginActualRecording();
                    return;
                }
                int secLeft = 3 - (int)(elapsedMs / 1000.0);
                if (secLeft < 1) secLeft = 1;
                float prog = (float)((elapsedMs % 1000.0) / 1000.0);
                if (_countdownForm != null && !_countdownForm.IsDisposed)
                {
                    _countdownForm.UpdateCountdown(secLeft, prog);
                }
            };
            _countdownTimer.Start();
        }

        private void StopCountdownUi()
        {
            _inCountdown = false;
            _countdownClock.Stop();
            if (_countdownTimer != null)
            {
                _countdownTimer.Stop();
                _countdownTimer.Dispose();
                _countdownTimer = null;
            }
            if (_countdownForm != null)
            {
                if (!_countdownForm.IsDisposed) _countdownForm.Close();
                _countdownForm.Dispose();
                _countdownForm = null;
            }
        }

        private void BeginActualRecording()
        {
            if (_disposed || _cancelRequested) return;
            _elapsedSec = 0;
            _dotOn = true;
            _hud.UpdateStatus(0, false, true);
            _uiTimer.Start();

            _worker = new Thread(RecordLoop);
            _worker.IsBackground = true;
            _worker.Priority = ThreadPriority.AboveNormal;
            _worker.SetApartmentState(ApartmentState.MTA);
            _worker.Name = "CoolSnapshotRecorder";
            _worker.Start();
        }

        private static int ComputeAdaptiveBitrate(int w, int h, int fps, RecordQuality q)
        {
            double bpp = (q == RecordQuality.SD) ? 0.12 : (q == RecordQuality.HD ? 0.18 : 0.24);
            // 60fps 下用 sqrt 平滑缩放码率，兼顾超清画质与体积
            double effFps = 30.0 * Math.Sqrt(Math.Max(15, fps) / 30.0);
            long raw = (long)Math.Round(w * (double)h * effFps * bpp);
            long minB = (q == RecordQuality.SD) ? 2000000L : (q == RecordQuality.HD ? 4000000L : 8000000L);
            long maxB = (q == RecordQuality.SD) ? 8000000L : (q == RecordQuality.HD ? 14000000L : 24000000L);
            if (raw < minB) raw = minB;
            if (raw > maxB) raw = maxB;
            return (int)raw;
        }

        private sealed class VideoPacket
        {
            public byte[] Data;
            public long TimestampHns;
            public long DurationHns;
        }

        private void RecordLoop()
        {
            bool timerBoosted = false;
            try
            {
                // 提升 Windows 线程调度定时器精度至 1ms（默认 15.6ms 会导致 30/60fps 严重抖动掉帧）
                timerBoosted = (NativeMethods.timeBeginPeriod(1) == 0);

                if (_format == RecordFormat.Mp4)
                {
                    int fps = (_quality == RecordQuality.SD) ? 24 : (_quality == RecordQuality.HD ? 30 : 60);
                    int bitrate = ComputeAdaptiveBitrate(_captureRect.Width, _captureRect.Height, fps, _quality);
                    double frameIntervalMs = 1000.0 / fps;
                    long defaultDurHns = 10000000L / fps;
                    bool wantAudio = _enableSystemAudio || _enableMicAudio;

                    AudioMixerEngine mixer = null;
                    if (wantAudio)
                    {
                        try
                        {
                            mixer = new AudioMixerEngine(_enableSystemAudio, _enableMicAudio);
                            if (!mixer.HasAnySource) { mixer.Dispose(); mixer = null; }
                        }
                        catch
                        {
                            if (mixer != null) { mixer.Dispose(); mixer = null; }
                        }
                    }

                    using (NativeMethods.ScreenRegionCapturer cap = new NativeMethods.ScreenRegionCapturer(_captureRect))
                    using (Mp4SinkWriterEncoder enc = new Mp4SinkWriterEncoder(_tempPath, _captureRect.Width, _captureRect.Height, fps, bitrate, mixer != null))
                    {
                        Stopwatch sw = Stopwatch.StartNew();
                        object pauseLock = new object();
                        double pausedAccumMs = 0;
                        double pauseStartMs = -1;
                        int stopWorkers = 0;

                        // ---- 双线程视频抓屏/编码流水线（3 槽循环队列，隐藏编码耗时，逼近 BitBlt 硬件上限） ----
                        const int poolSize = 3;
                        Queue<VideoPacket> freeQ = new Queue<VideoPacket>(poolSize);
                        Queue<VideoPacket> workQ = new Queue<VideoPacket>(poolSize);
                        for (int i = 0; i < poolSize; i++)
                        {
                            freeQ.Enqueue(new VideoPacket { Data = new byte[cap.ByteLength] });
                        }
                        object qLock = new object();
                        AutoResetEvent workReady = new AutoResetEvent(false);
                        string encErr = null;

                        Thread encThread = new Thread((ThreadStart)delegate
                        {
                            try
                            {
                                while (true)
                                {
                                    VideoPacket pkt = null;
                                    lock (qLock)
                                    {
                                        if (workQ.Count > 0) pkt = workQ.Dequeue();
                                        else if (Thread.VolatileRead(ref stopWorkers) != 0) break;
                                    }
                                    if (pkt == null)
                                    {
                                        workReady.WaitOne(15);
                                        continue;
                                    }
                                    enc.WriteFrameTopDown(pkt.Data, cap.Stride, pkt.TimestampHns, pkt.DurationHns);
                                    _framesWritten++;
                                    lock (qLock) { freeQ.Enqueue(pkt); }
                                }
                            }
                            catch (Exception ex) { encErr = ex.Message; }
                        });
                        encThread.IsBackground = true;
                        encThread.Priority = ThreadPriority.AboveNormal;
                        encThread.SetApartmentState(ApartmentState.MTA);
                        encThread.Name = "CoolSnapVideoEnc";
                        encThread.Start();

                        // ---- 独立音频采集混音写入线程（20ms = 960 帧 PCM16，按墙钟对齐自动补零防漂移） ----
                        Thread audThread = null;
                        if (mixer != null && enc.HasAudioTrack)
                        {
                            audThread = new Thread((ThreadStart)delegate
                            {
                                const int chunkFrames = 960; // 20ms @ 48kHz
                                const long chunkDurHns = 200000L;
                                byte[] pcm = new byte[chunkFrames * WasapiAudioSource.TargetChannels * 2];
                                long audioFramesWritten = 0;
                                while (Thread.VolatileRead(ref stopWorkers) == 0 && !_cancelRequested)
                                {
                                    if (_paused)
                                    {
                                        mixer.SetPaused(true);
                                        Thread.Sleep(20);
                                        continue;
                                    }
                                    mixer.SetPaused(false);
                                    double recMs;
                                    lock (pauseLock)
                                    {
                                        double now = sw.Elapsed.TotalMilliseconds;
                                        double effPaused = (pauseStartMs >= 0) ? (pausedAccumMs + (now - pauseStartMs)) : pausedAccumMs;
                                        recMs = now - effPaused;
                                    }
                                    long expectedFrames = (long)Math.Floor((recMs / 1000.0) * WasapiAudioSource.TargetSampleRate);
                                    if (audioFramesWritten + chunkFrames > expectedFrames)
                                    {
                                        Thread.Sleep(5);
                                        continue;
                                    }
                                    int nBytes = mixer.PullMixedPcm16(chunkFrames, pcm);
                                    long tsHns = (long)Math.Round(audioFramesWritten * 10000000.0 / WasapiAudioSource.TargetSampleRate);
                                    enc.WriteAudioPcm16(pcm, nBytes, tsHns, chunkDurHns);
                                    audioFramesWritten += chunkFrames;
                                }
                            });
                            audThread.IsBackground = true;
                            audThread.Priority = ThreadPriority.AboveNormal;
                            audThread.SetApartmentState(ApartmentState.MTA);
                            audThread.Name = "CoolSnapAudioEnc";
                            audThread.Start();
                        }

                        // ---- 抓屏主线程：精确节拍 + BitBlt 与编码并行 ----
                        double nextFrameMs = 0;
                        long lastTsHns = -1;

                        while (!_stopRequested && !_cancelRequested && encErr == null)
                        {
                            double nowRawMs = sw.Elapsed.TotalMilliseconds;
                            if (_paused)
                            {
                                lock (pauseLock) { if (pauseStartMs < 0) pauseStartMs = nowRawMs; }
                                Thread.Sleep(20);
                                continue;
                            }
                            lock (pauseLock)
                            {
                                if (pauseStartMs >= 0)
                                {
                                    pausedAccumMs += (nowRawMs - pauseStartMs);
                                    pauseStartMs = -1;
                                    nextFrameMs = nowRawMs - pausedAccumMs;
                                }
                            }

                            double recMs = nowRawMs - pausedAccumMs;
                            double remain = nextFrameMs - recMs;
                            if (remain > 0)
                            {
                                if (remain > 2.5) Thread.Sleep(1);
                                else Thread.SpinWait(60);
                                continue;
                            }

                            VideoPacket freePkt = null;
                            lock (qLock) { if (freeQ.Count > 0) freePkt = freeQ.Dequeue(); }
                            if (freePkt == null)
                            {
                                Thread.Sleep(1);
                                continue;
                            }

                            if (cap.CaptureToBuffer(freePkt.Data, true))
                            {
                                long tsHns = (long)Math.Round(recMs * 10000.0);
                                if (lastTsHns >= 0 && tsHns <= lastTsHns) tsHns = lastTsHns + 10000L;
                                long durHns = (lastTsHns >= 0) ? Math.Max(defaultDurHns / 2, tsHns - lastTsHns) : defaultDurHns;
                                freePkt.TimestampHns = tsHns;
                                freePkt.DurationHns = durHns;
                                lastTsHns = tsHns;
                                lock (qLock) { workQ.Enqueue(freePkt); }
                                workReady.Set();
                            }
                            else
                            {
                                lock (qLock) { freeQ.Enqueue(freePkt); }
                            }

                            nextFrameMs += frameIntervalMs;
                            double afterMs = sw.Elapsed.TotalMilliseconds - pausedAccumMs;
                            if (afterMs - nextFrameMs > frameIntervalMs * 1.5)
                            {
                                nextFrameMs = afterMs;
                            }
                        }

                        Thread.VolatileWrite(ref stopWorkers, 1);
                        workReady.Set();
                        encThread.Join(5000);
                        if (audThread != null) audThread.Join(2000);
                        workReady.Dispose();
                        if (mixer != null) mixer.Dispose();
                        if (encErr != null) _workerError = encErr;
                        if (!_cancelRequested) enc.FinalizeFile();
                    }
                }
                else
                {
                    int fps = (_quality == RecordQuality.SD) ? 24 : (_quality == RecordQuality.HD ? 30 : 60);
                    int maxW = (_quality == RecordQuality.SD) ? 640 : (_quality == RecordQuality.HD ? 860 : 1080);
                    int outW = _captureRect.Width;
                    int outH = _captureRect.Height;
                    if (outW > maxW)
                    {
                        outH = Math.Max(16, (int)Math.Round(outH * (maxW / (double)outW)));
                        outW = maxW;
                    }
                    double frameIntervalMs = 1000.0 / fps;
                    int defaultDelayCs = Math.Max(2, (int)Math.Round(100.0 / fps));

                    using (NativeMethods.ScreenRegionCapturer cap = new NativeMethods.ScreenRegionCapturer(_captureRect))
                    using (AnimatedGifEncoder gif = new AnimatedGifEncoder(_tempPath, outW, outH))
                    {
                        // GIF 双线程抓屏/编码流水线（4 槽缓冲队列，杜绝量化与 LZW 阻塞抓屏掉帧！）
                        const int poolSize = 4;
                        Queue<VideoPacket> freeQ = new Queue<VideoPacket>(poolSize);
                        Queue<VideoPacket> workQ = new Queue<VideoPacket>(poolSize);
                        for (int i = 0; i < poolSize; i++)
                        {
                            freeQ.Enqueue(new VideoPacket { Data = new byte[cap.ByteLength] });
                        }
                        object qLock = new object();
                        AutoResetEvent workReady = new AutoResetEvent(false);
                        int stopWorkers = 0;
                        string encErr = null;

                        Thread encThread = new Thread((ThreadStart)delegate
                        {
                            try
                            {
                                while (true)
                                {
                                    VideoPacket pkt = null;
                                    lock (qLock)
                                    {
                                        if (workQ.Count > 0) pkt = workQ.Dequeue();
                                        else if (Thread.VolatileRead(ref stopWorkers) != 0) break;
                                    }
                                    if (pkt == null)
                                    {
                                        workReady.WaitOne(15);
                                        continue;
                                    }
                                    int delayCs = (int)pkt.DurationHns;
                                    gif.AddFrame(pkt.Data, _captureRect.Width, _captureRect.Height, cap.Stride, delayCs);
                                    _framesWritten++;
                                    lock (qLock) { freeQ.Enqueue(pkt); }
                                }
                            }
                            catch (Exception ex) { encErr = ex.Message; }
                        });
                        encThread.IsBackground = true;
                        encThread.Priority = ThreadPriority.AboveNormal;
                        encThread.Name = "CoolSnapGifEnc";
                        encThread.Start();

                        Stopwatch sw = Stopwatch.StartNew();
                        double nextFrameMs = 0;
                        double pausedAccumMs = 0;
                        double pauseStartMs = -1;
                        double lastRecMs = -1;

                        while (!_stopRequested && !_cancelRequested && encErr == null)
                        {
                            double nowRawMs = sw.Elapsed.TotalMilliseconds;
                            if (_paused)
                            {
                                if (pauseStartMs < 0) pauseStartMs = nowRawMs;
                                Thread.Sleep(25);
                                continue;
                            }
                            if (pauseStartMs >= 0)
                            {
                                pausedAccumMs += (nowRawMs - pauseStartMs);
                                pauseStartMs = -1;
                                nextFrameMs = nowRawMs - pausedAccumMs;
                            }

                            double recMs = nowRawMs - pausedAccumMs;
                            double remain = nextFrameMs - recMs;
                            if (remain > 0)
                            {
                                if (remain > 2.5) Thread.Sleep(1);
                                else Thread.SpinWait(60);
                                continue;
                            }

                            VideoPacket freePkt = null;
                            lock (qLock) { if (freeQ.Count > 0) freePkt = freeQ.Dequeue(); }
                            if (freePkt == null)
                            {
                                Thread.Sleep(1);
                                continue;
                            }

                            if (cap.CaptureToBuffer(freePkt.Data, true))
                            {
                                int delayCs = (lastRecMs >= 0)
                                    ? Math.Max(2, Math.Min(100, (int)Math.Round((recMs - lastRecMs) / 10.0)))
                                    : defaultDelayCs;
                                freePkt.DurationHns = delayCs;
                                lastRecMs = recMs;
                                lock (qLock) { workQ.Enqueue(freePkt); }
                                workReady.Set();
                            }
                            else
                            {
                                lock (qLock) { freeQ.Enqueue(freePkt); }
                            }

                            nextFrameMs += frameIntervalMs;
                            double afterMs = sw.Elapsed.TotalMilliseconds - pausedAccumMs;
                            if (afterMs - nextFrameMs > frameIntervalMs * 1.5)
                            {
                                nextFrameMs = afterMs;
                            }
                        }

                        Thread.VolatileWrite(ref stopWorkers, 1);
                        workReady.Set();
                        encThread.Join(5000);
                        workReady.Dispose();
                        if (encErr != null) _workerError = encErr;
                        if (!_cancelRequested) gif.FinalizeFile();
                    }
                }
            }
            catch (Exception ex)
            {
                _workerError = ex.Message;
            }
            finally
            {
                if (timerBoosted)
                {
                    try { NativeMethods.timeEndPeriod(1); } catch { }
                }
            }
        }

        private void CancelRecording()
        {
            _cancelRequested = true;
            _stopRequested = true;
            StopCountdownUi();
            _uiTimer.Stop();
            if (_worker != null && _worker.IsAlive) _worker.Join(2000);
            TryDeleteTemp();
            Close();
        }

        private void StopAndSave()
        {
            if (_inCountdown)
            {
                CancelRecording();
                return;
            }
            if (_stopRequested) return;
            _stopRequested = true;
            _uiTimer.Stop();
            _hud.SetSaving(true);
            Application.DoEvents();

            if (_worker != null && _worker.IsAlive) _worker.Join(5000);
            string err = _workerError;
            string tempFile = _tempPath;
            int frames = _framesWritten;
            int durSec = Math.Max(1, _elapsedSec);
            RecordFormat fmt = _format;
            Rectangle rect = _captureRect;
            Action<string, RecordFormat> onDone = OnCompleted;

            Close();

            if (!string.IsNullOrEmpty(err) || frames == 0 || !File.Exists(tempFile))
            {
                TryDeleteTempFile(tempFile);
                MessageBox.Show(
                    Lang.T("录屏保存失败：\r\n", "Recording failed:\r\n") + (err ?? Lang.T("未捕获到画面帧。", "No frames captured.")),
                    Lang.T("截图工具", "Cool Snapshot"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 完全对齐 QQ：录制完成后弹出深色预览窗，底部提供「复制」与「下载」！
            RecordPreviewForm preview = new RecordPreviewForm(tempFile, fmt, rect.Width, rect.Height, durSec, rect);
            preview.OnSaved = onDone;
            preview.Show();
        }

        private void TryDeleteTemp()
        {
            TryDeleteTempFile(_tempPath);
        }

        private static void TryDeleteTempFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        public void Close()
        {
            Dispose();
            if (OnClosed != null) OnClosed();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopRequested = true;
            StopCountdownUi();
            if (_uiTimer != null) { _uiTimer.Stop(); _uiTimer.Dispose(); }
            if (_worker != null && _worker.IsAlive && Thread.CurrentThread != _worker)
            {
                _worker.Join(1000);
            }
            for (int i = 0; i < _borders.Count; i++)
            {
                if (_borders[i] != null && !_borders[i].IsDisposed) _borders[i].Close();
                if (_borders[i] != null) _borders[i].Dispose();
            }
            _borders.Clear();
            if (_hud != null && !_hud.IsDisposed) { _hud.Close(); _hud.Dispose(); }
        }
    }
}
