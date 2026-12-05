using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private const int RtManifest = 24;
    private const uint LoadLibraryAsDataFile = 0x00000002;

    private static Task TestBuiltExeManifestAsync()
    {
        string executablePath = Path.Combine(AppContext.BaseDirectory, "CustomTrigger.exe");
        True(File.Exists(executablePath), $"Built executable is missing: {executablePath}");

        string manifest = ReadManifestResource(executablePath);
        XDocument document = XDocument.Parse(manifest, LoadOptions.PreserveWhitespace);
        XElement identity = document.Descendants()
            .Single(element => element.Name.LocalName == "assemblyIdentity");
        XElement executionLevel = document.Descendants()
            .Single(element => element.Name.LocalName == "requestedExecutionLevel");
        XElement dpiAware = document.Descendants()
            .Single(element => element.Name.LocalName == "dpiAware");
        XElement dpiAwareness = document.Descendants()
            .Single(element => element.Name.LocalName == "dpiAwareness");

        Equal("MyApplication.app", (string?)identity.Attribute("name"));
        Equal("1.0.0.0", (string?)identity.Attribute("version"));
        Equal("asInvoker", (string?)executionLevel.Attribute("level"));
        Equal("false", (string?)executionLevel.Attribute("uiAccess"));
        Equal("true/pm", dpiAware.Value.Trim());
        Equal("PerMonitorV2", dpiAwareness.Value.Trim());

        Console.WriteLine("      RT_MANIFEST: " +
                          "<dpiAware>true/pm</dpiAware>; " +
                          "<dpiAwareness>PerMonitorV2</dpiAwareness>");
        return Task.CompletedTask;
    }

    private static string ReadManifestResource(string executablePath)
    {
        IntPtr module = LoadLibraryEx(executablePath, IntPtr.Zero, LoadLibraryAsDataFile);
        True(module != IntPtr.Zero,
            $"LoadLibraryEx failed for {executablePath}: {new Win32Exception().Message}");

        try
        {
            IntPtr resource = FindResource(module, new IntPtr(1), new IntPtr(RtManifest));
            if (resource == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "The built executable has no RT_MANIFEST resource ID 1.");
            }

            uint size = SizeofResource(module, resource);
            if (size == 0 || size > int.MaxValue)
            {
                throw new InvalidOperationException($"Invalid RT_MANIFEST size: {size}.");
            }

            IntPtr loaded = LoadResource(module, resource);
            if (loaded == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "LoadResource failed for RT_MANIFEST.");
            }

            IntPtr data = LockResource(loaded);
            if (data == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "LockResource failed for RT_MANIFEST.");
            }

            byte[] bytes = new byte[(int)size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return DecodeManifest(bytes).Trim('\0', '\uFEFF');
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    private static string DecodeManifest(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(
        string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindResource(
        IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LockResource(IntPtr resource);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);
}
