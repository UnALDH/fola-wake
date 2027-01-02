using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace FolaWake
{
    /// <summary>
    /// 基于 Windows CoreAudio (IMMNotificationClient) 的默认录音设备热插拔监视器。
    /// 仅关注 eCapture (麦克风/采集设备) 的默认设备切换，忽略播放设备与无关硬件插拔，
    /// 并通过 1.5s 防抖合并系统连续触发的角色切换通知。
    /// </summary>
    internal sealed class AudioDeviceWatcher : IDisposable
    {
        private static readonly Guid ClsidMMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private const int DebounceMs = 1500;

        private readonly object _lock = new object();
        private IMMDeviceEnumerator _enumerator;
        private NotificationClient _client;
        private bool _registered;
        private Timer _debounceTimer;
        private string _pendingDeviceId;
        private bool _disposed;

        public event Action<string> DefaultCaptureDeviceChanged;

        public bool IsActive { get; private set; }

        public AudioDeviceWatcher(Action<string> initLogger)
        {
            TryInitialize(initLogger);
        }

        private void TryInitialize(Action<string> initLogger)
        {
            IMMDeviceEnumerator enumerator = null;
            NotificationClient client = null;
            bool registered = false;

            try
            {
                Type comType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator, false);
                if (comType == null)
                {
                    Log(initLogger, I18n.T(
                        "CoreAudio 设备监视器不可用（未找到 MMDeviceEnumerator CLSID），已降级运行。",
                        "CoreAudio device watcher unavailable (MMDeviceEnumerator CLSID not found); continuing in fallback mode."));
                    return;
                }

                object instance = Activator.CreateInstance(comType);
                enumerator = instance as IMMDeviceEnumerator;
                if (enumerator == null)
                {
                    if (instance != null && Marshal.IsComObject(instance))
                    {
                        try { Marshal.ReleaseComObject(instance); } catch { }
                    }
                    Log(initLogger, I18n.T(
                        "CoreAudio 设备监视器初始化失败（无法获取 IMMDeviceEnumerator 接口），已降级运行。",
                        "CoreAudio device watcher failed to query IMMDeviceEnumerator; continuing in fallback mode."));
                    return;
                }

                client = new NotificationClient(this);
                int hr = enumerator.RegisterEndpointNotificationCallback(client);
                if (hr < 0)
                {
                    Marshal.ThrowExceptionForHR(hr);
                }

                registered = true;
                lock (_lock)
                {
                    if (_disposed)
                    {
                        // 极少数竞态下构造尚未结束即被释放，稍后在锁外清理
                    }
                    else
                    {
                        _enumerator = enumerator;
                        _client = client;
                        _registered = true;
                        IsActive = true;
                        enumerator = null;
                        client = null;
                        registered = false;
                    }
                }
            }
            catch (Exception ex)
            {
                Log(initLogger, I18n.T(
                    "CoreAudio 默认麦克风热插拔监视器启动失败，已安全降级不影响主监听: ",
                    "CoreAudio default microphone watcher failed to initialize; safely degraded without affecting listening: ") + ex.Message);
            }
            finally
            {
                if (enumerator != null)
                {
                    if (registered && client != null)
                    {
                        try { enumerator.UnregisterEndpointNotificationCallback(client); } catch { }
                    }
                    try { Marshal.ReleaseComObject(enumerator); } catch { }
                }
            }
        }

        internal void HandleDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
        {
            // 严格过滤非采集设备，避免播放设备、显示器音频、U 盘或键鼠变更引起误重启
            if (flow != EDataFlow.eCapture)
            {
                return;
            }

            // SAPI SetInputToDefaultAudioDevice 依赖 Console / Multimedia 默认录音设备
            if (role != ERole.eConsole && role != ERole.eMultimedia)
            {
                return;
            }

            lock (_lock)
            {
                if (_disposed) return;

                _pendingDeviceId = defaultDeviceId ?? string.Empty;
                if (_debounceTimer == null)
                {
                    _debounceTimer = new Timer(OnDebounceElapsed, null, DebounceMs, Timeout.Infinite);
                }
                else
                {
                    try
                    {
                        _debounceTimer.Change(DebounceMs, Timeout.Infinite);
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        private void OnDebounceElapsed(object state)
        {
            string deviceId;
            lock (_lock)
            {
                if (_disposed) return;
                deviceId = _pendingDeviceId ?? string.Empty;
            }

            Action<string> handler = DefaultCaptureDeviceChanged;
            if (handler != null)
            {
                try
                {
                    handler(deviceId);
                }
                catch
                {
                }
            }
        }

        private static void Log(Action<string> logger, string msg)
        {
            if (logger != null)
            {
                try { logger(msg); } catch { }
            }
        }

        public void Dispose()
        {
            IMMDeviceEnumerator enumeratorToRelease;
            NotificationClient clientToUnregister;
            bool wasRegistered;
            Timer timerToDispose;

            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                IsActive = false;

                timerToDispose = _debounceTimer;
                _debounceTimer = null;

                enumeratorToRelease = _enumerator;
                _enumerator = null;

                clientToUnregister = _client;
                _client = null;

                wasRegistered = _registered;
                _registered = false;
            }

            if (timerToDispose != null)
            {
                try { timerToDispose.Dispose(); } catch { }
            }

            // 锁外注销 COM 回调并释放接口，避免与 CoreAudio 回调线程发生锁顺序死锁
            if (enumeratorToRelease != null)
            {
                if (wasRegistered && clientToUnregister != null)
                {
                    try { enumeratorToRelease.UnregisterEndpointNotificationCallback(clientToUnregister); } catch { }
                }
                try { Marshal.ReleaseComObject(enumeratorToRelease); } catch { }
            }
        }

        internal enum EDataFlow
        {
            eRender = 0,
            eCapture = 1,
            eAll = 2
        }

        internal enum ERole
        {
            eConsole = 0,
            eMultimedia = 1,
            eCommunications = 2
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyKey
        {
            public Guid FormatId;
            public int PropertyId;
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IntPtr ppDevices);

            [PreserveSig]
            int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IntPtr ppEndpoint);

            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IntPtr ppDevice);

            [PreserveSig]
            int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);

            [PreserveSig]
            int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
        }

        [ComImport]
        [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMNotificationClient
        {
            [PreserveSig]
            int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, uint dwNewState);

            [PreserveSig]
            int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);

            [PreserveSig]
            int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);

            [PreserveSig]
            int OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string pwstrDefaultDeviceId);

            [PreserveSig]
            int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PropertyKey key);
        }

        [ComVisible(true)]
        [ClassInterface(ClassInterfaceType.None)]
        private sealed class NotificationClient : IMMNotificationClient
        {
            private readonly AudioDeviceWatcher _owner;

            public NotificationClient(AudioDeviceWatcher owner)
            {
                _owner = owner;
            }

            public int OnDeviceStateChanged(string pwstrDeviceId, uint dwNewState)
            {
                return 0;
            }

            public int OnDeviceAdded(string pwstrDeviceId)
            {
                return 0;
            }

            public int OnDeviceRemoved(string pwstrDeviceId)
            {
                return 0;
            }

            public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string pwstrDefaultDeviceId)
            {
                try
                {
                    _owner.HandleDefaultDeviceChanged(flow, role, pwstrDefaultDeviceId);
                }
                catch
                {
                }
                return 0;
            }

            public int OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
            {
                return 0;
            }
        }
    }
}
