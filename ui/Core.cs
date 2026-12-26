using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Lunarion
{
    [Flags]
    enum Status { Connected = 512, Video = 1, Ready = 2, Manual = 4, Paused = 8, Released = 16,
                  Unload = 32, Failed = 64, Measuring = 128, Cycling = 1024, Battery = 2048 }
    enum ActionId { Apply = 1, Pause, Stop, Unload, Startup, Report, Reload, Playlist, StopPlaylist, PreviewLook, RestoreLook }

    static class Core
    {
        public static readonly string Exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Lunarion.Core.exe");
        public static string Current => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Lunarion", "LastVideo", null) as string;
        public static string Startup => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run",
                                                         "Lunarion.Core", null) as string;
        [StructLayout(LayoutKind.Sequential)]
        struct Packet { public IntPtr Id; public int Bytes; public IntPtr Data; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW")]
        static extern IntPtr Send(IntPtr hwnd, uint msg, IntPtr sender, IntPtr data, uint flags, uint timeout, out IntPtr result);

        static IntPtr Controller => FindWindow("Lunarion.Controller", null);
        public static void Start()
        {
            if (Controller != IntPtr.Zero) return;
            using (Process.Start(new ProcessStartInfo(Exe, "--startup") { UseShellExecute = false })) {}
        }

        public static bool FromThisFolder()
        {
            using (var process = ProcessForMeter()) return process != null;
        }

        public static Process ProcessForMeter()
        {
            var target = Controller;
            if (target == IntPtr.Zero || GetWindowThreadProcessId(target, out int pid) == 0) return null;
            var process = Process.GetProcessById(pid);
            if (string.Equals(process.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) return process;
            process.Dispose();
            return null;
        }

        public static Status State()
        {
            var target = Controller;
            if (target == IntPtr.Zero || Send(target, 0x8008, IntPtr.Zero, IntPtr.Zero, 2, 200, out var s) == IntPtr.Zero)
                return 0;
            return (Status)s.ToInt32();
        }

        public static bool Appearance(IntPtr sender,string path,Variant look)
        {
            using (var stream=new MemoryStream())
            using (var writer=new BinaryWriter(stream))
            {
                writer.Write(path.Length);
                writer.Write(System.Text.Encoding.Unicode.GetBytes(path));
                if (look!=null) writer.Write(look.Encode());
                return SendPacket(sender,look==null ? ActionId.RestoreLook : ActionId.PreviewLook,stream.ToArray());
            }
        }

        public static bool Command(IntPtr sender, ActionId id, string path = null) =>
            SendPacket(sender,id,path==null ? null : System.Text.Encoding.Unicode.GetBytes(path));

        static bool SendPacket(IntPtr sender, ActionId id, byte[] bytes)
        {
            var target = Controller;
            if (target == IntPtr.Zero || GetWindowThreadProcessId(target, out int pid) == 0) return false;
            using (var process = Process.GetProcessById(pid))
                if (!string.Equals(process.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) return false;
            var packet = new Packet { Id = (IntPtr)(int)id, Bytes = bytes?.Length ?? 0,
                                      Data = bytes==null ? IntPtr.Zero : Marshal.AllocHGlobal(bytes.Length) };
            if (bytes!=null) Marshal.Copy(bytes,0,packet.Data,bytes.Length);
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf(packet));
            try
            {
                Marshal.StructureToPtr(packet, ptr, false);
                return Send(target, 0x004A, sender, ptr, 2, 2000, out var result) != IntPtr.Zero && result != IntPtr.Zero;
            }
            finally { Marshal.FreeHGlobal(ptr); Marshal.FreeHGlobal(packet.Data); }
        }
    }
}
