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
        private static readonly Guid MFVideoFormat_H264 = new Guid("34363248-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71");

        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MF_MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        private static readonly Guid MF_MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        private static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid MF_MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        private static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");
        private static readonly Guid MF_SINK_WRITER_DISABLE_THROTTLING = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4e");

        private const int MFVideoInterlace_Progressive = 2;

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
        private IMFSinkWriter _writer;
        private uint _streamIndex;
        private bool _mfStarted = false;
        private bool _finalized = false;
        private bool _hasSample = false;
        private bool _disposed = false;

        public int Width { get { return _width; } }
        public int Height { get { return _height; } }
        public int Fps { get { return _fps; } }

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

                CheckHr(outType.SetGUID(ref gMajor, ref gVideo), "SetGUID(major out)");
                CheckHr(outType.SetGUID(ref gSub, ref gH264), "SetGUID(h264)");
                CheckHr(outType.SetUINT32(ref gBitrate, (uint)Math.Max(500000, bitrate)), "SetUINT32(bitrate)");
                CheckHr(outType.SetUINT32(ref gInterlace, MFVideoInterlace_Progressive), "SetUINT32(interlace out)");
                CheckHr(outType.SetUINT64(ref gFrameSize, Pack2UInt32((uint)_width, (uint)_height)), "SetUINT64(frameSize out)");
                CheckHr(outType.SetUINT64(ref gFrameRate, Pack2UInt32((uint)_fps, 1)), "SetUINT64(frameRate out)");
                CheckHr(outType.SetUINT64(ref gPar, Pack2UInt32(1, 1)), "SetUINT64(par out)");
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
                CheckHr(_writer.SetInputMediaType(_streamIndex, inType, null), "SetInputMediaType");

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
        /// 写入一帧 Top-Down RGB32 原始像素（内部自动垂直翻转适配 RGB32 底向上兼容性，极速 memcpy）。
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
                CheckHr(_writer.WriteSample(_streamIndex, sample), "WriteSample");
                _hasSample = true;
            }
            finally
            {
                if (sample != null) Marshal.ReleaseComObject(sample);
                if (buf != null) Marshal.ReleaseComObject(buf);
            }
        }

        public void FinalizeFile()
        {
            if (_disposed || _finalized || _writer == null) return;
            _finalized = true;
            if (_hasSample)
            {
                _writer.DoFinalize();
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
    /// 零第三方依赖 GIF89a 动画编码器（NETSCAPE2.0 无限循环 + 8-8-4/6-7-6 色彩量化 + LZW 压缩 + 帧间差异裁剪）。
    /// </summary>
    internal sealed class AnimatedGifEncoder : IDisposable
    {
        private readonly Stream _out;
        private readonly int _width;
        private readonly int _height;
        private readonly byte[] _palette; // 256 * 3 RGB
        private readonly byte[] _lookup;  // 32*32*32 -> palette index
        private byte[] _prevIndices;
        private bool _headerWritten = false;
        private bool _disposed = false;

        public AnimatedGifEncoder(string outputPath, int width, int height)
        {
            _width = Math.Max(1, width);
            _height = Math.Max(1, height);
            _out = new BufferedStream(new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None), 65536);

            // 高质量 256 色均衡全局调色板：216 色 Web 安全立方体 (6x6x6) + 40 阶平滑灰度
            _palette = new byte[256 * 3];
            int idx = 0;
            int[] levels = new int[] { 0, 51, 102, 153, 204, 255 };
            for (int r = 0; r < 6; r++)
                for (int g = 0; g < 6; g++)
                    for (int b = 0; b < 6; b++)
                    {
                        _palette[idx++] = (byte)levels[r];
                        _palette[idx++] = (byte)levels[g];
                        _palette[idx++] = (byte)levels[b];
                    }
            for (int i = 0; i < 40; i++)
            {
                byte gray = (byte)(i * 255 / 39);
                _palette[idx++] = gray;
                _palette[idx++] = gray;
                _palette[idx++] = gray;
            }

            // 预计算 15-bit RGB (32x32x32) -> 调色板索引映射表（O(1) 极速量化，零浮点运算！）
            _lookup = new byte[32768];
            for (int r5 = 0; r5 < 32; r5++)
            {
                int r = (r5 << 3) | (r5 >> 2);
                for (int g5 = 0; g5 < 32; g5++)
                {
                    int g = (g5 << 3) | (g5 >> 2);
                    for (int b5 = 0; b5 < 32; b5++)
                    {
                        int b = (b5 << 3) | (b5 >> 2);
                        int best = 0;
                        int bestDist = int.MaxValue;
                        for (int p = 0; p < 256; p++)
                        {
                            int dr = r - _palette[p * 3];
                            int dg = g - _palette[p * 3 + 1];
                            int db = b - _palette[p * 3 + 2];
                            int dist = dr * dr * 30 + dg * dg * 59 + db * db * 11;
                            if (dist < bestDist)
                            {
                                bestDist = dist;
                                best = p;
                                if (dist == 0) break;
                            }
                        }
                        _lookup[(r5 << 10) | (g5 << 5) | b5] = (byte)best;
                    }
                }
            }
        }

        private void WriteHeader()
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
            _out.Write(_palette, 0, _palette.Length);

            // NETSCAPE2.0 无限循环扩展块
            byte[] netscape = new byte[]
            {
                0x21, 0xFF, 0x0B,
                0x4E, 0x45, 0x54, 0x53, 0x43, 0x41, 0x50, 0x45, 0x32, 0x2E, 0x30,
                0x03, 0x01, 0x00, 0x00, 0x00
            };
            _out.Write(netscape, 0, netscape.Length);
        }

        public void AddFrame(byte[] bgrx, int srcW, int srcH, int srcStride, int delayCs)
        {
            if (_disposed) return;
            WriteHeader();

            byte[] indices = new byte[_width * _height];
            if (srcW == _width && srcH == _height)
            {
                for (int y = 0; y < _height; y++)
                {
                    int rowSrc = y * srcStride;
                    int rowDst = y * _width;
                    for (int x = 0; x < _width; x++)
                    {
                        int si = rowSrc + x * 4;
                        int key = ((bgrx[si + 2] >> 3) << 10) | ((bgrx[si + 1] >> 3) << 5) | (bgrx[si] >> 3);
                        indices[rowDst + x] = _lookup[key];
                    }
                }
            }
            else
            {
                // 极速最近邻缩放
                for (int y = 0; y < _height; y++)
                {
                    int sy = (int)((long)y * srcH / _height);
                    if (sy >= srcH) sy = srcH - 1;
                    int rowSrc = sy * srcStride;
                    int rowDst = y * _width;
                    for (int x = 0; x < _width; x++)
                    {
                        int sx = (int)((long)x * srcW / _width);
                        if (sx >= srcW) sx = srcW - 1;
                        int si = rowSrc + sx * 4;
                        int key = ((bgrx[si + 2] >> 3) << 10) | ((bgrx[si + 1] >> 3) << 5) | (bgrx[si] >> 3);
                        indices[rowDst + x] = _lookup[key];
                    }
                }
            }

            // 计算帧间差异边界盒，大幅减小桌面 UI 录屏 GIF 体积
            int lx = 0, ly = 0, fw = _width, fh = _height;
            if (_prevIndices != null)
            {
                int minX = _width, minY = _height, maxX = -1, maxY = -1;
                for (int y = 0; y < _height; y++)
                {
                    int ro = y * _width;
                    for (int x = 0; x < _width; x++)
                    {
                        int i = ro + x;
                        if (indices[i] != _prevIndices[i])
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
                    // 完全静止帧：输出 1x1 占位复用上一帧
                    lx = 0; ly = 0; fw = 1; fh = 1;
                }
                else
                {
                    lx = minX; ly = minY;
                    fw = maxX - minX + 1;
                    fh = maxY - minY + 1;
                }
            }
            _prevIndices = indices;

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
            _out.WriteByte(0x00); // use global color table

            // LZW Data (8-bit min code size)
            byte[] subPixels;
            if (lx == 0 && ly == 0 && fw == _width && fh == _height)
            {
                subPixels = indices;
            }
            else
            {
                subPixels = new byte[fw * fh];
                for (int y = 0; y < fh; y++)
                {
                    Buffer.BlockCopy(indices, (ly + y) * _width + lx, subPixels, y * fw, fw);
                }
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

            // 开放寻址哈希表 (8192)，远快于 Dictionary，零装箱零 GC！
            const int hashSize = 8192;
            const int hashMask = hashSize - 1;
            int[] htKey = new int[hashSize];
            int[] htVal = new int[hashSize];
            for (int i = 0; i < hashSize; i++) htKey[i] = -1;

            int bitBuf = 0;
            int bitCnt = 0;
            byte[] block = new byte[255];
            int blockLen = 0;

            Action<int> emit = delegate(int code)
            {
                bitBuf |= (code << bitCnt);
                bitCnt += codeSize;
                while (bitCnt >= 8)
                {
                    block[blockLen++] = (byte)(bitBuf & 0xFF);
                    bitBuf >>= 8;
                    bitCnt -= 8;
                    if (blockLen == 255)
                    {
                        _out.WriteByte(255);
                        _out.Write(block, 0, 255);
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
                    while (htKey[slot] != -1)
                    {
                        if (htKey[slot] == key)
                        {
                            prefix = htVal[slot];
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
                            htKey[slot] = key;
                            htVal[slot] = nextCode++;
                            if (nextCode > maxCode && codeSize < 12)
                            {
                                codeSize++;
                                maxCode = 1 << codeSize;
                            }
                        }
                        else
                        {
                            emit(clearCode);
                            for (int h = 0; h < hashSize; h++) htKey[h] = -1;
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
                block[blockLen++] = (byte)(bitBuf & 0xFF);
            }
            if (blockLen > 0)
            {
                _out.WriteByte((byte)blockLen);
                _out.Write(block, 0, blockLen);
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
            if (!_headerWritten) WriteHeader();
            _out.WriteByte(0x3B); // GIF trailer
            _out.Flush();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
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

        private readonly Rectangle _captureRect;
        private readonly RecordFormat _format;
        private readonly RecordQuality _quality;
        private readonly float _s;
        private readonly string _tempPath;
        private readonly List<BorderBarForm> _borders = new List<BorderBarForm>();
        private readonly RecordHudForm _hud;
        private readonly System.Windows.Forms.Timer _uiTimer;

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
            _uiTimer.Start();

            _worker = new Thread(RecordLoop);
            _worker.IsBackground = true;
            _worker.SetApartmentState(ApartmentState.MTA);
            _worker.Name = "CoolSnapshotRecorder";
            _worker.Start();
        }

        private void RecordLoop()
        {
            try
            {
                if (_format == RecordFormat.Mp4)
                {
                    int fps = (_quality == RecordQuality.SD) ? 15 : (_quality == RecordQuality.HD ? 24 : 30);
                    int bitrate = (_quality == RecordQuality.SD) ? 2500000 : (_quality == RecordQuality.HD ? 5000000 : 10000000);
                    double frameIntervalMs = 1000.0 / fps;
                    long frameDurationHns = 10000000L / fps;

                    using (NativeMethods.ScreenRegionCapturer cap = new NativeMethods.ScreenRegionCapturer(_captureRect))
                    using (Mp4SinkWriterEncoder enc = new Mp4SinkWriterEncoder(_tempPath, _captureRect.Width, _captureRect.Height, fps, bitrate))
                    {
                        byte[] buf = new byte[cap.ByteLength];
                        Stopwatch sw = Stopwatch.StartNew();
                        double nextFrameMs = 0;
                        long writtenHns = 0;
                        while (!_stopRequested && !_cancelRequested)
                        {
                            if (_paused)
                            {
                                Thread.Sleep(40);
                                nextFrameMs = sw.Elapsed.TotalMilliseconds;
                                continue;
                            }
                            double nowMs = sw.Elapsed.TotalMilliseconds;
                            if (nowMs < nextFrameMs)
                            {
                                int wait = (int)(nextFrameMs - nowMs);
                                if (wait > 1) Thread.Sleep(Math.Min(wait, 15));
                                continue;
                            }
                            if (cap.CaptureToBuffer(buf))
                            {
                                enc.WriteFrameTopDown(buf, cap.Stride, writtenHns, frameDurationHns);
                                writtenHns += frameDurationHns;
                                _framesWritten++;
                            }
                            nextFrameMs += frameIntervalMs;
                            if (sw.Elapsed.TotalMilliseconds - nextFrameMs > frameIntervalMs * 2)
                            {
                                nextFrameMs = sw.Elapsed.TotalMilliseconds;
                            }
                        }
                        if (!_cancelRequested) enc.FinalizeFile();
                    }
                }
                else
                {
                    int fps = (_quality == RecordQuality.SD) ? 10 : (_quality == RecordQuality.HD ? 15 : 20);
                    int maxW = (_quality == RecordQuality.SD) ? 640 : (_quality == RecordQuality.HD ? 960 : _captureRect.Width);
                    int outW = _captureRect.Width;
                    int outH = _captureRect.Height;
                    if (outW > maxW)
                    {
                        outH = Math.Max(16, (int)Math.Round(outH * (maxW / (double)outW)));
                        outW = maxW;
                    }
                    double frameIntervalMs = 1000.0 / fps;
                    int delayCs = Math.Max(2, (int)Math.Round(100.0 / fps));

                    using (NativeMethods.ScreenRegionCapturer cap = new NativeMethods.ScreenRegionCapturer(_captureRect))
                    using (AnimatedGifEncoder gif = new AnimatedGifEncoder(_tempPath, outW, outH))
                    {
                        byte[] buf = new byte[cap.ByteLength];
                        Stopwatch sw = Stopwatch.StartNew();
                        double nextFrameMs = 0;
                        while (!_stopRequested && !_cancelRequested)
                        {
                            if (_paused)
                            {
                                Thread.Sleep(40);
                                nextFrameMs = sw.Elapsed.TotalMilliseconds;
                                continue;
                            }
                            double nowMs = sw.Elapsed.TotalMilliseconds;
                            if (nowMs < nextFrameMs)
                            {
                                int wait = (int)(nextFrameMs - nowMs);
                                if (wait > 1) Thread.Sleep(Math.Min(wait, 20));
                                continue;
                            }
                            if (cap.CaptureToBuffer(buf))
                            {
                                gif.AddFrame(buf, _captureRect.Width, _captureRect.Height, cap.Stride, delayCs);
                                _framesWritten++;
                            }
                            nextFrameMs += frameIntervalMs;
                            if (sw.Elapsed.TotalMilliseconds - nextFrameMs > frameIntervalMs * 2)
                            {
                                nextFrameMs = sw.Elapsed.TotalMilliseconds;
                            }
                        }
                        if (!_cancelRequested) gif.FinalizeFile();
                    }
                }
            }
            catch (Exception ex)
            {
                _workerError = ex.Message;
            }
        }

        private void CancelRecording()
        {
            _cancelRequested = true;
            _stopRequested = true;
            _uiTimer.Stop();
            if (_worker != null && _worker.IsAlive) _worker.Join(2000);
            TryDeleteTemp();
            Close();
        }

        private void StopAndSave()
        {
            if (_stopRequested) return;
            _stopRequested = true;
            _uiTimer.Stop();
            _hud.SetSaving(true);
            Application.DoEvents();

            if (_worker != null && _worker.IsAlive) _worker.Join(5000);
            string err = _workerError;
            string tempFile = _tempPath;
            int frames = _framesWritten;
            RecordFormat fmt = _format;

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

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                bool isMp4 = (fmt == RecordFormat.Mp4);
                sfd.Title = isMp4 ? Lang.T("保存录屏 (MP4)", "Save Recording (MP4)") : Lang.T("保存录屏 (GIF)", "Save Recording (GIF)");
                sfd.Filter = isMp4
                    ? Lang.T("MP4 视频 (*.mp4)|*.mp4", "MP4 Video (*.mp4)|*.mp4")
                    : Lang.T("GIF 动图 (*.gif)|*.gif", "GIF Animation (*.gif)|*.gif");
                sfd.FileName = Lang.T("录屏_", "Record_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + (isMp4 ? ".mp4" : ".gif");
                sfd.DefaultExt = isMp4 ? "mp4" : "gif";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        if (File.Exists(sfd.FileName)) File.Delete(sfd.FileName);
                        File.Move(tempFile, sfd.FileName);
                        if (OnCompleted != null) OnCompleted(sfd.FileName, fmt);
                    }
                    catch
                    {
                        try
                        {
                            File.Copy(tempFile, sfd.FileName, true);
                            TryDeleteTempFile(tempFile);
                            if (OnCompleted != null) OnCompleted(sfd.FileName, fmt);
                        }
                        catch (Exception ex2)
                        {
                            TryDeleteTempFile(tempFile);
                            MessageBox.Show(Lang.T("保存录屏文件失败：\r\n", "Failed to save recording:\r\n") + ex2.Message,
                                Lang.T("截图工具", "Cool Snapshot"),
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                }
                else
                {
                    TryDeleteTempFile(tempFile);
                }
            }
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
