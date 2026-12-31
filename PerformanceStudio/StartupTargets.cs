using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace PerformanceStudio;

// What a startup entry really starts. App is set only when the program passed every approval check.
internal sealed record StartupTarget(string Command, string? App);

// Only programs on this list can be turned off. Everything else is report-only.
internal static class ApprovedApps
{
    private static readonly (string Name, string File, string Publisher)[] List =
    [
        ("Gemini", "GeminiAppLauncher.exe", "Google LLC"),
        ("Ollama", "ollama app.exe", "Ollama Inc.")
    ];

    public static string? Match(string? program, Func<string, string?> publisher)
    {
        if (program == null) return null;
        string file = Path.GetFileName(program);
        var app = List.FirstOrDefault(a => a.File.Equals(file, StringComparison.OrdinalIgnoreCase));
        return app.Name != null && publisher(program) == app.Publisher ? app.Name : null;
    }

    // Accepts only a full local path to an .exe with no arguments. Anything ambiguous stays report-only.
    public static string? Program(string command)
    {
        var quoted = Regex.Match(command, "^\"([^\"]+)\"$");
        string path = quoted.Success ? quoted.Groups[1].Value : command;
        if (!quoted.Success && path.Any(char.IsWhiteSpace)) return null;
        return LocalExe(path) ? path : null;
    }

    public static bool LocalExe(string path) => Regex.IsMatch(path, @"^[A-Za-z]:\\[^/:*?""<>|%]+\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
        && Path.GetFullPath(path).Equals(path, StringComparison.OrdinalIgnoreCase);
}

internal static class Shortcut
{
    public static (string Path, string Arguments, string Folder) Read(string file)
    {
        var link = (IShellLink)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(file, 0);
            StringBuilder path = new(1024), arguments = new(4096), folder = new(1024);
            link.GetPath(path, path.Capacity, 0, 0);
            link.GetArguments(arguments, arguments.Capacity);
            link.GetWorkingDirectory(folder, folder.Capacity);
            return (path.ToString(), arguments.ToString(), folder.ToString());
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, nint data, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
    }
}

// Asks Windows whether a file's embedded signature is valid, and who signed it. Never goes online, so it doesn't check for revoked certificates.
internal static class Signature
{
    public static string? Publisher(string path)
    {
        // Holding the file open stops it being replaced while Windows checks it.
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var info = new FileInfoData { Size = (uint)Marshal.SizeOf<FileInfoData>(), Path = path, Handle = file.DangerousGetHandle() };
        nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoData>());
        Marshal.StructureToPtr(info, pointer, false);
        var data = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), Ui = 2, Union = 1, File = pointer, Action = 1, Flags = 0x3010 };
        var policy = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        try
        {
            if (WinVerifyTrust(-1, ref policy, ref data) != 0) return null;
            nint provider = WTHelperProvDataFromStateData(data.State);
            nint signer = provider == 0 ? 0 : WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            nint certificate = signer == 0 ? 0 : WTHelperGetProvCertFromChain(signer, 0);
            if (certificate == 0) return null;
            using var signedBy = new X509Certificate2(Marshal.ReadIntPtr(certificate, nint.Size));
            return signedBy.GetNameInfo(X509NameType.SimpleName, false);
        }
        finally
        {
            data.Action = 2;
            _ = WinVerifyTrust(-1, ref policy, ref data);
            Marshal.DestroyStructure<FileInfoData>(pointer);
            Marshal.FreeHGlobal(pointer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoData
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public nint Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint PolicyData, SipData;
        public uint Ui, Revocation, Union;
        public nint File;
        public uint Action;
        public nint State, Url;
        public uint Flags, UiContext;
        public nint Settings;
    }

    [DllImport("wintrust.dll")]
    private static extern int WinVerifyTrust(nint window, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll")]
    private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll")]
    private static extern nint WTHelperGetProvSignerFromChain(nint provider, uint index, [MarshalAs(UnmanagedType.Bool)] bool counter, uint counterIndex);
    [DllImport("wintrust.dll")]
    private static extern nint WTHelperGetProvCertFromChain(nint signer, uint index);
}
