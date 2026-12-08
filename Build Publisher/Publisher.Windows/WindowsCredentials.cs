using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace StarSeagulls.Publisher.Windows;

// Windows Generic Credentials, scoped to the current Windows account. No secret file fallback.
internal static class WindowsCredentials
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias, UserName;
    }
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool WriteNative(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ReadNative(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteNative(string target, uint type, uint flags);
    [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr buffer);
    public static string? Read(string target)
    {
        if (!ReadNative(target, 1, 0, out var pointer))
        {
            if (Marshal.GetLastWin32Error() == 1168) return null;
            throw new PublisherException("Stockage sécurisé Windows indisponible.");
        }
        try
        {
            var value = Marshal.PtrToStructure<Credential>(pointer);
            if (value.CredentialBlobSize > 2560 || value.CredentialBlobSize % 2 != 0) throw new PublisherException("Autorisation Windows incompatible.");
            return Marshal.PtrToStringUni(value.CredentialBlob, (int)value.CredentialBlobSize / 2) ?? "";
        }
        finally { CredFree(pointer); }
    }
    public static void Write(string target, string token)
    {
        if (Encoding.Unicode.GetByteCount(token) > 2560) throw new PublisherException("Autorisation trop longue pour le stockage Windows.");
        var pointer = Marshal.StringToCoTaskMemUni(token);
        try
        {
            var value = new Credential { Type = 1, TargetName = target, CredentialBlobSize = (uint)Encoding.Unicode.GetByteCount(token), CredentialBlob = pointer, Persist = 2, UserName = target.StartsWith("StarSeagullsPublisher/ForgejoPublication/", StringComparison.Ordinal) ? "Forgejo publication access" : "Forgejo read access" };
            if (!WriteNative(ref value, 0)) throw new PublisherException("Impossible de mémoriser l'autorisation dans Windows.");
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(pointer); }
    }
    public static void Forget(string target)
    {
        if (!DeleteNative(target, 1, 0) && Marshal.GetLastWin32Error() != 1168) throw new PublisherException("Impossible d'oublier l'autorisation Windows.");
    }
}
