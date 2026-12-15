using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// Only CH270 output reports. No control or feature requests.
sealed class Display : IOutput
{
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List_SizeW(out int n, ref Guid g, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, [Out] char[] list, int n, int flags);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr sa,
        int disposition, uint flags, IntPtr template);
    [DllImport("hid.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern byte HidD_GetProductString(SafeFileHandle h, StringBuilder product, int bytes);
    [DllImport("hid.dll")] static extern byte HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] static extern byte HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool WriteFile(SafeFileHandle h, IntPtr b, int size, out int n, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr ov, out int n, bool wait);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr ov);

    static SafeFileHandle Open(string path, bool write)
    {
        var h = CreateFileW(path, write ? 0x40000000u : 0, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        return h;
    }

    static bool Matches(SafeFileHandle h)
    {
        var name = new StringBuilder(128);
        if (HidD_GetProductString(h, name, 256)==0 || name.ToString()!="CH270-DIGITAL") return false;
        IntPtr p;
        if (HidD_GetPreparsedData(h, out p)==0) return false;
        try {
            var caps = new ushort[32];
            return HidP_GetCaps(p, caps)==0x110000 && caps[0]==1 && caps[1]==255 && caps[3]==64;
        } finally { HidD_FreePreparsedData(p); }
    }

    internal static string Find()
    {
        Guid g;
        HidD_GetHidGuid(out g);
        int n;
        if (CM_Get_Device_Interface_List_SizeW(out n, ref g, null, 0)!=0)
            throw new Exception("HID list size unavailable.");
        var list = new char[n];
        if (CM_Get_Device_Interface_ListW(ref g, null, list, n, 0)!=0)
            throw new Exception("HID enumeration failed. Retry after device changes.");
        string match = null;
        foreach (string path in new string(list).Split((char)0)) {
            if (!path.StartsWith(@"\\?\hid#vid_3633&pid_0016#", StringComparison.OrdinalIgnoreCase)) continue;
            using (var h = Open(path, false)) {
                if (!Matches(h)) continue;
                if (match!=null) throw new Exception("Multiple matching devices.");
                match = path;
            }
        }
        if (match==null) throw new Exception("No matching CH270.");

        return match;
    }

    static void Send(SafeFileHandle h, byte[] b)
    {
        using (var done = new ManualResetEvent(false)) {
            int size = Marshal.SizeOf(typeof(NativeOverlapped));
            IntPtr p = Marshal.AllocHGlobal(size + 64);
            try {
                var ov = new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() };
                Marshal.StructureToPtr(ov, p, false);
                IntPtr payload = IntPtr.Add(p, size);
                Marshal.Copy(b, 0, payload, 64);
                int n;
                if (!WriteFile(h, payload, 64, out n, p)) {
                    int err = Marshal.GetLastWin32Error();
                    if (err != 997) throw new Win32Exception(err);
                    bool timeout = !done.WaitOne(1500);
                    if (timeout) CancelIoEx(h, p);
                    // Drain the request before freeing its storage, even when cancelled.
                    bool ok = GetOverlappedResult(h, p, out n, true);
                    if (timeout) throw new TimeoutException("HID write timed out.");
                    if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                if (n!=64) throw new Exception("Short HID write: " + n);
            } finally { Marshal.FreeHGlobal(p); }
        }
    }

    SafeFileHandle device;

    public void Write(byte[] packet)
    {
        if(packet.Length != 64) throw new ArgumentException("Expected a 64-byte report.");
        try {
            if(device == null) {
                device = Open(Find(), true);
                if(!Matches(device)) throw new Exception("Unexpected HID identity.");
            }
            Send(device, packet);
        } catch {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if(device != null) device.Dispose();
        device = null;
    }
}
