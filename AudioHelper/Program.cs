using System;
using System.IO;
using System.Reflection;

namespace SegmentMetronome.AudioHelper
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 2) return Fail();
            string endpointId;
            try { endpointId = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(args[1])); }
            catch { return Fail(); }

            object mixer = null;
            object lines = null;
            try
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string mixerPath = Path.Combine(root, "Creative", "Creative App", "Creative.Platform.Mixer.dll");
                if (!File.Exists(mixerPath)) return Fail();
                Assembly assembly = Assembly.LoadFrom(mixerPath);
                Type mixerType = assembly.GetType("Creative.Platform.Mixer.MixerLine", true);
                mixer = Activator.CreateInstance(mixerType, new object[] { endpointId });
                lines = mixerType.GetMethod("GetMonitoringLines").Invoke(mixer, null);
                var enumerable = lines as System.Collections.IEnumerable;
                if (enumerable == null) return Fail();

                object lineIn = null;
                foreach (object candidate in enumerable)
                {
                    string connector = (string)candidate.GetType().GetMethod("GetConnectorName").Invoke(candidate, null);
                    if (string.Equals(connector, "Line", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(connector, "Line In", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(connector, "Line-In", StringComparison.OrdinalIgnoreCase))
                    { lineIn = candidate; break; }
                }
                if (lineIn == null) return NoLineIn();

                Type lineType = lineIn.GetType();
                string command = args[0];
                if (string.Equals(command, "probe", StringComparison.OrdinalIgnoreCase))
                {
                    bool muted = (bool)lineType.GetMethod("GetMute").Invoke(lineIn, null);
                    Console.WriteLine("LINEIN|" + (muted ? "1" : "0"));
                    return 0;
                }
                if (string.Equals(command, "mute", StringComparison.OrdinalIgnoreCase))
                {
                    bool wasMuted = (bool)lineType.GetMethod("GetMute").Invoke(lineIn, null);
                    if (!wasMuted) lineType.GetMethod("SetMute").Invoke(lineIn, new object[] { true });
                    Console.WriteLine("LINEIN|" + (wasMuted ? "1" : "0"));
                    return 0;
                }
                if (string.Equals(command, "restore", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
                {
                    bool wasMuted = args[2] == "1";
                    lineType.GetMethod("SetMute").Invoke(lineIn, new object[] { wasMuted });
                    Console.WriteLine("OK");
                    return 0;
                }
                return Fail();
            }
            catch { return Fail(); }
            finally { if (mixer != null) Release(mixer); }
        }

        private static void Release(object mixer)
        { try { mixer.GetType().GetMethod("ReleaseMonitoringLines").Invoke(mixer, null); } catch { } }

        private static int NoLineIn()
        { Console.WriteLine("NO_LINEIN"); return 2; }

        private static int Fail()
        { Console.WriteLine("ERROR"); return 1; }
    }
}
