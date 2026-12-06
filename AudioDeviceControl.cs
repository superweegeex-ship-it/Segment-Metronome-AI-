using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace SegmentMetronome
{
    internal sealed class AudioDeviceInfo
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public AudioDeviceInfo(string id, string name) { Id = id; Name = name; }
        public override string ToString() { return Name; }
    }

    internal sealed class AudioMuteSession : IDisposable
    {
        private Action restore;
        public AudioMuteSession(Action restore) { this.restore = restore; }
        public void Dispose()
        {
            var action = restore;
            restore = null;
            if (action != null) { try { action(); } catch { } }
        }
    }

    internal static class AudioDeviceControl
    {
        private const int ClsCtxAll = 23;
        private const uint DeviceStateActive = 1;
        private static readonly Guid FriendlyNameKey = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
        private static readonly Guid EndpointVolumeId = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

        public static IList<AudioDeviceInfo> GetOutputDevices()
        {
            var result = new List<AudioDeviceInfo>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(DataFlow.Render, DeviceStateActive, out collection));
                uint count;
                Marshal.ThrowExceptionForHR(collection.GetCount(out count));
                string defaultId = GetDefaultId(enumerator);
                var others = new List<AudioDeviceInfo>();
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice device = null;
                    try
                    {
                        Marshal.ThrowExceptionForHR(collection.Item(i, out device));
                        string id = GetId(device);
                        string name = GetFriendlyName(device);
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;
                        var item = new AudioDeviceInfo(id, name);
                        if (string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)) result.Add(item);
                        else others.Add(item);
                    }
                    finally { ReleaseCom(device); }
                }
                result.AddRange(others);
            }
            catch { }
            finally { ReleaseCom(collection); ReleaseCom(enumerator); }
            return result;
        }

        public static AudioMuteSession Mute(string endpointId)
        { return Mute(endpointId, false); }

        public static AudioMuteSession Mute(string endpointId, bool allowOutputFallback)
        {
            if (string.IsNullOrEmpty(endpointId)) return null;
            AudioMuteSession session = TryMuteCreativeLineIn(endpointId);
            return session ?? (allowOutputFallback ? MuteOutputEndpoint(endpointId) : null);
        }

        private static AudioMuteSession TryMuteCreativeLineIn(string endpointId)
        {
            try
            {
                string command = RunHelper("mute", endpointId);
                if (string.IsNullOrEmpty(command) || !command.StartsWith("LINEIN|", StringComparison.Ordinal)) return null;
                bool wasMuted = command.EndsWith("1", StringComparison.Ordinal);
                return new AudioMuteSession(() => RunHelper("restore", endpointId, wasMuted ? "1" : "0"));
            }
            catch { return null; }
        }

        private static string RunHelper(string command, string endpointId, string state = null)
        {
            string helper = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "SegmentMetronome.AudioHelper.exe");
            if (!File.Exists(helper)) return null;
            string encodedId = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(endpointId));
            var start = new ProcessStartInfo
            {
                FileName = helper,
                Arguments = command + " " + encodedId + (state == null ? string.Empty : " " + state),
                WorkingDirectory = Path.GetDirectoryName(helper),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var process = Process.Start(start))
            {
                if (process == null || !process.WaitForExit(2500))
                {
                    try { if (process != null) process.Kill(); } catch { }
                    return null;
                }
                return process.StandardOutput.ReadToEnd().Trim();
            }
        }

        private static AudioMuteSession MuteOutputEndpoint(string endpointId)
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioEndpointVolume volume = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                Marshal.ThrowExceptionForHR(enumerator.GetDevice(endpointId, out device));
                Guid iid = EndpointVolumeId;
                Marshal.ThrowExceptionForHR(device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out volume));
                bool wasMuted;
                Marshal.ThrowExceptionForHR(volume.GetMute(out wasMuted));
                if (!wasMuted)
                {
                    Guid context = Guid.Empty;
                    Marshal.ThrowExceptionForHR(volume.SetMute(true, ref context));
                }
                IAudioEndpointVolume capturedVolume = volume;
                volume = null;
                return new AudioMuteSession(() =>
                {
                    try
                    {
                        if (!wasMuted)
                        {
                            Guid context = Guid.Empty;
                            capturedVolume.SetMute(false, ref context);
                        }
                    }
                    finally { ReleaseCom(capturedVolume); }
                });
            }
            catch
            {
                ReleaseCom(volume);
                return null;
            }
            finally { ReleaseCom(device); ReleaseCom(enumerator); }
        }

        private static string GetDefaultId(IMMDeviceEnumerator enumerator)
        {
            IMMDevice device = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out device) == 0) return GetId(device);
                return null;
            }
            finally { ReleaseCom(device); }
        }

        private static string GetId(IMMDevice device)
        {
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (device.GetId(out ptr) != 0 || ptr == IntPtr.Zero) return null;
                return Marshal.PtrToStringUni(ptr);
            }
            finally { if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr); }
        }

        private static string GetFriendlyName(IMMDevice device)
        {
            IPropertyStore store = null;
            try
            {
                if (device.OpenPropertyStore(0, out store) != 0) return null;
                var key = new PropertyKey { FormatId = FriendlyNameKey, PropertyId = 14 };
                PropVariant value;
                if (store.GetValue(ref key, out value) != 0) return null;
                try { return value.ValueType == 31 ? Marshal.PtrToStringUni(value.StringValue) : null; }
                finally { PropVariantClear(ref value); }
            }
            finally { ReleaseCom(store); }
        }

        private static void ReleaseCom(object value)
        { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }

        private enum DataFlow { Render = 0 }
        private enum Role { Console = 0, Multimedia = 1 }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(DataFlow flow, uint stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(DataFlow flow, Role role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.Interface)] out IAudioEndpointVolume volume);
            [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
            [PreserveSig] int GetId(out IntPtr id);
            [PreserveSig] int GetState(out uint state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid FormatId; public uint PropertyId; }

        [StructLayout(LayoutKind.Explicit)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort ValueType;
            [FieldOffset(8)] public IntPtr StringValue;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float level);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
            [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
            [PreserveSig] int VolumeStepUp(ref Guid context);
            [PreserveSig] int VolumeStepDown(ref Guid context);
            [PreserveSig] int QueryHardwareSupport(out uint supportMask);
            [PreserveSig] int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
        }
    }
}
