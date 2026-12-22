using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using KinectCore.Models;

namespace KinectCore.Services
{
    /// <summary>
    /// Zero-dependency DirectShow capture source allowing ANY Windows UVC webcam, capture card,
    /// virtual camera (OBS/NDI), or phone-camera bridge (DroidCam/Iriun/Camo) to drive
    /// Kinect Omni-Suite RGB workspaces natively when no Kinect sensor is selected.
    /// </summary>
    public sealed class DirectShowWebcamSource : IDisposable
    {
        private static readonly Guid CLSID_SystemDeviceEnum = new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86");
        private static readonly Guid CLSID_VideoInputDeviceCategory = new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
        private static readonly Guid CLSID_FilterGraph = new Guid("E436EBB3-524F-11CE-9F53-0020AF0BA770");
        private static readonly Guid CLSID_CaptureGraphBuilder2 = new Guid("BF87B6E1-8C27-11D0-B3F0-00AA003761C5");
        private static readonly Guid CLSID_SampleGrabber = new Guid("C1F400A0-3F08-11D3-9F0B-006008039E37");
        private static readonly Guid CLSID_NullRenderer = new Guid("C1F400A4-3F08-11D3-9F0B-006008039E37");
        private static readonly Guid IID_IBaseFilter = new Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770");
        private static readonly Guid IID_IPropertyBag = new Guid("55272A00-42CB-11CE-8135-00AA004BB851");
        private static readonly Guid MEDIATYPE_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid MEDIASUBTYPE_RGB24 = new Guid("E436EB7D-524F-11CE-9F53-0020AF0BA770");
        private static readonly Guid PIN_CATEGORY_CAPTURE = new Guid("FB6C4281-0353-11D1-905F-0000C0CC16BA");
        private static readonly Guid FORMAT_VideoInfo = new Guid("05589F80-C356-11CE-BF01-00AA0055595A");

        private readonly object lockObj = new object();
        private IGraphBuilder graph;
        private ICaptureGraphBuilder2 builder;
        private IMediaControl mediaControl;
        private IBaseFilter sourceFilter;
        private IBaseFilter grabberFilter;
        private IBaseFilter nullRenderer;
        private ISampleGrabber sampleGrabber;
        private SampleCallbackHandler callbackHandler;

        private int width = 640;
        private int height = 480;
        private int frameNumber;
        private bool running;
        private byte[] bgraBuffer;

        public event EventHandler<VideoFrameBuffer> FrameReady;
        public bool IsRunning { get { lock (this.lockObj) { return this.running; } } }

        public bool Start(string devicePathOrId, out string error)
        {
            error = null;
            this.Stop();

            lock (this.lockObj)
            {
                try
                {
                    this.sourceFilter = BindDeviceByPath(devicePathOrId);
                    if (this.sourceFilter == null)
                    {
                        error = "Camera device could not be bound via DirectShow.";
                        return false;
                    }

                    this.graph = (IGraphBuilder)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_FilterGraph));
                    this.builder = (ICaptureGraphBuilder2)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_CaptureGraphBuilder2));
                    this.builder.SetFiltergraph(this.graph);
                    this.graph.AddFilter(this.sourceFilter, "Video Source");

                    this.grabberFilter = (IBaseFilter)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_SampleGrabber));
                    this.sampleGrabber = (ISampleGrabber)this.grabberFilter;

                    var mt = new AMMediaType
                    {
                        majorType = MEDIATYPE_Video,
                        subType = MEDIASUBTYPE_RGB24,
                        formatType = FORMAT_VideoInfo
                    };
                    this.sampleGrabber.SetMediaType(mt);
                    this.sampleGrabber.SetBufferSamples(false);
                    this.sampleGrabber.SetOneShot(false);
                    this.graph.AddFilter(this.grabberFilter, "Sample Grabber");

                    this.nullRenderer = (IBaseFilter)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_NullRenderer));
                    this.graph.AddFilter(this.nullRenderer, "Null Renderer");

                    Guid cat = PIN_CATEGORY_CAPTURE;
                    Guid med = MEDIATYPE_Video;
                    int hr = this.builder.RenderStream(ref cat, ref med, this.sourceFilter, this.grabberFilter, this.nullRenderer);
                    if (hr < 0)
                    {
                        error = string.Format("DirectShow RenderStream failed (0x{0:X8}).", hr);
                        this.ReleaseGraph();
                        return false;
                    }

                    var connected = new AMMediaType();
                    if (this.sampleGrabber.GetConnectedMediaType(connected) == 0 && connected.formatPtr != IntPtr.Zero)
                    {
                        var vih = (VideoInfoHeader)Marshal.PtrToStructure(connected.formatPtr, typeof(VideoInfoHeader));
                        this.width = Math.Max(16, vih.BmiHeader.Width);
                        this.height = Math.Max(16, Math.Abs(vih.BmiHeader.Height));
                        Marshal.FreeCoTaskMem(connected.formatPtr);
                    }

                    this.bgraBuffer = new byte[this.width * this.height * 4];
                    this.frameNumber = 0;
                    this.callbackHandler = new SampleCallbackHandler(this);
                    this.sampleGrabber.SetCallback(this.callbackHandler, 1); // 1 = BufferCB

                    this.mediaControl = (IMediaControl)this.graph;
                    this.mediaControl.Run();
                    this.running = true;
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    this.ReleaseGraph();
                    return false;
                }
            }
        }

        public void Stop()
        {
            lock (this.lockObj)
            {
                this.running = false;
                this.ReleaseGraph();
            }
        }

        private void OnBuffer(double sampleTime, IntPtr pBuffer, int bufferLen)
        {
            if (!this.running || pBuffer == IntPtr.Zero || bufferLen <= 0) return;
            int w = this.width;
            int h = this.height;
            int expected = w * h * 3;
            if (bufferLen < expected || this.bgraBuffer == null || this.bgraBuffer.Length != w * h * 4) return;

            byte[] rgb = new byte[expected];
            Marshal.Copy(pBuffer, rgb, 0, expected);

            // Convert bottom-up BGR24 from DirectShow to top-down BGRA32 for WPF
            byte[] dst = this.bgraBuffer;
            int strideRgb = w * 3;
            int strideBgra = w * 4;
            for (int y = 0; y < h; y++)
            {
                int srcRow = (h - 1 - y) * strideRgb;
                int dstRow = y * strideBgra;
                for (int x = 0; x < w; x++)
                {
                    int si = srcRow + x * 3;
                    int di = dstRow + x * 4;
                    dst[di] = rgb[si];
                    dst[di + 1] = rgb[si + 1];
                    dst[di + 2] = rgb[si + 2];
                    dst[di + 3] = 255;
                }
            }

            this.FrameReady?.Invoke(this, new VideoFrameBuffer
            {
                Width = w,
                Height = h,
                Bgra32Pixels = dst,
                TimestampMs = (long)(sampleTime * 1000.0),
                IsInfrared = false,
                FrameNumber = ++this.frameNumber
            });
        }

        private static IBaseFilter BindDeviceByPath(string targetPath)
        {
            object devEnumObj = Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_SystemDeviceEnum));
            IEnumMoniker enumMon = null;
            try
            {
                var devEnum = (ICreateDevEnum)devEnumObj;
                Guid cat = CLSID_VideoInputDeviceCategory;
                if (devEnum.CreateClassEnumerator(ref cat, out enumMon, 0) != 0 || enumMon == null) return null;

                IMoniker[] mon = new IMoniker[1];
                int idx = 0;
                while (enumMon.Next(1, mon, IntPtr.Zero) == 0 && mon[0] != null)
                {
                    object bagObj = null;
                    try
                    {
                        Guid bagId = IID_IPropertyBag;
                        mon[0].BindToStorage(null, null, ref bagId, out bagObj);
                        var bag = bagObj as IPropertyBag;
                        object pathObj;
                        string path = (bag != null && bag.Read("DevicePath", out pathObj, null) == 0 && pathObj != null) ? pathObj.ToString() : string.Empty;
                        bool match = string.Equals(path, targetPath, StringComparison.OrdinalIgnoreCase)
                            || string.Equals("webcam://" + idx, targetPath, StringComparison.OrdinalIgnoreCase);
                        idx++;
                        if (match)
                        {
                            Guid filterId = IID_IBaseFilter;
                            object filterObj;
                            mon[0].BindToObject(null, null, ref filterId, out filterObj);
                            return filterObj as IBaseFilter;
                        }
                    }
                    finally
                    {
                        if (bagObj != null && Marshal.IsComObject(bagObj)) Marshal.ReleaseComObject(bagObj);
                        Marshal.ReleaseComObject(mon[0]);
                    }
                }
            }
            finally
            {
                if (enumMon != null && Marshal.IsComObject(enumMon)) Marshal.ReleaseComObject(enumMon);
                if (devEnumObj != null && Marshal.IsComObject(devEnumObj)) Marshal.ReleaseComObject(devEnumObj);
            }
            return null;
        }

        private void ReleaseGraph()
        {
            try { if (this.mediaControl != null) this.mediaControl.Stop(); } catch { }
            try { if (this.sampleGrabber != null) this.sampleGrabber.SetCallback(null, 1); } catch { }
            ReleaseCom(ref this.sampleGrabber);
            ReleaseCom(ref this.grabberFilter);
            ReleaseCom(ref this.nullRenderer);
            ReleaseCom(ref this.sourceFilter);
            ReleaseCom(ref this.mediaControl);
            ReleaseCom(ref this.builder);
            ReleaseCom(ref this.graph);
            this.callbackHandler = null;
        }

        private static void ReleaseCom<T>(ref T obj) where T : class
        {
            if (obj != null)
            {
                if (Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
                obj = null;
            }
        }

        public void Dispose()
        {
            this.Stop();
        }

        private sealed class SampleCallbackHandler : ISampleGrabberCB
        {
            private readonly DirectShowWebcamSource owner;
            public SampleCallbackHandler(DirectShowWebcamSource owner) { this.owner = owner; }
            public int SampleCB(double sampleTime, IntPtr pSample) { return 0; }
            public int BufferCB(double sampleTime, IntPtr pBuffer, int bufferLen)
            {
                this.owner.OnBuffer(sampleTime, pBuffer, bufferLen);
                return 0;
            }
        }

        // --- DirectShow Capture Interfaces ---
        [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICreateDevEnum { [PreserveSig] int CreateClassEnumerator(ref Guid pType, out IEnumMoniker ppEnumMoniker, int dwFlags); }

        [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyBag { [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string pszPropName, out object pVar, object pErrorLog); }

        [ComImport, Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IBaseFilter { }

        [ComImport, Guid("56A868A9-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IGraphBuilder
        {
            [PreserveSig] int AddFilter(IBaseFilter pFilter, [MarshalAs(UnmanagedType.LPWStr)] string pName);
        }

        [ComImport, Guid("93E5A4E0-2D50-11D2-ABFA-00A0C9C6E38D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICaptureGraphBuilder2
        {
            [PreserveSig] int SetFiltergraph(IGraphBuilder pfg);
            [PreserveSig] int GetFiltergraph(out IGraphBuilder ppfg);
            [PreserveSig] int SetOutputFileName(ref Guid pType, [MarshalAs(UnmanagedType.LPWStr)] string lpstrFile, out IBaseFilter ppf, out IntPtr ppSink);
            [PreserveSig] int FindInterface(IntPtr pCategory, IntPtr pType, IBaseFilter pf, ref Guid riid, out object ppint);
            [PreserveSig] int RenderStream(ref Guid pCategory, ref Guid pType, [MarshalAs(UnmanagedType.IUnknown)] object pSource, IBaseFilter pfCompressor, IBaseFilter pfRenderer);
        }

        [ComImport, Guid("56A868B1-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface IMediaControl
        {
            [PreserveSig] int Run();
            [PreserveSig] int Pause();
            [PreserveSig] int Stop();
        }

        [ComImport, Guid("6B652FFF-11FE-4FCE-92AD-0266B5D7C78F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISampleGrabber
        {
            [PreserveSig] int SetOneShot([MarshalAs(UnmanagedType.Bool)] bool oneShot);
            [PreserveSig] int SetMediaType([MarshalAs(UnmanagedType.LPStruct)] AMMediaType pmt);
            [PreserveSig] int GetConnectedMediaType([MarshalAs(UnmanagedType.LPStruct)] AMMediaType pmt);
            [PreserveSig] int SetBufferSamples([MarshalAs(UnmanagedType.Bool)] bool bufferThem);
            [PreserveSig] int GetCurrentBuffer(ref int pBufferSize, IntPtr pBuffer);
            [PreserveSig] int GetCurrentSample(out IntPtr ppSample);
            [PreserveSig] int SetCallback(ISampleGrabberCB pCallback, int whichMethodToCallback);
        }

        [ComImport, Guid("0579154A-2B53-4994-B0D0-E773148EFF85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISampleGrabberCB
        {
            [PreserveSig] int SampleCB(double sampleTime, IntPtr pSample);
            [PreserveSig] int BufferCB(double sampleTime, IntPtr pBuffer, int bufferLen);
        }

        [StructLayout(LayoutKind.Sequential)]
        private sealed class AMMediaType
        {
            public Guid majorType;
            public Guid subType;
            [MarshalAs(UnmanagedType.Bool)] public bool fixedSizeSamples;
            [MarshalAs(UnmanagedType.Bool)] public bool temporalCompression;
            public int sampleSize;
            public Guid formatType;
            public IntPtr unkPtr;
            public int formatSize;
            public IntPtr formatPtr;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct VideoInfoHeader
        {
            public Rect SrcRect, TargetRect;
            public int BitRate, BitErrorRate;
            public long AvgTimePerFrame;
            public BitmapInfoHeader BmiHeader;
        }
    }
}
