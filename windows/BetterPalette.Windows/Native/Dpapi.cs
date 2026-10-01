// DPAPI (CryptProtectData / CryptUnprotectData), current-user scope: only this Windows account on
// this machine can unwrap the data. Raw P/Invoke instead of the System.Security.Cryptography.ProtectedData
// NuGet package.

using System.Runtime.InteropServices;

namespace BetterPalette.Native;

internal static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string? szDataDescr, ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    // Ties blobs to this app: another program calling CryptUnprotectData as the same user also needs this.
    private static readonly byte[] Entropy = "BetterPalette.clipboard.v1"u8.ToArray();

    public static byte[] Protect(byte[] plain) => Run(plain, protect: true, Entropy);

    public static byte[] Unprotect(byte[] sealedData) => Run(sealedData, protect: false, Entropy);

    /// <summary>With another app-specific entropy (secrets.dat uses its own, so the two blobs aren't interchangeable).</summary>
    public static byte[] Protect(byte[] plain, byte[] entropy) => Run(plain, protect: true, entropy);

    public static byte[] Unprotect(byte[] sealedData, byte[] entropy) => Run(sealedData, protect: false, entropy);

    private static byte[] Run(byte[] input, bool protect, byte[] entropy)
    {
        var inHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var inBlob = new DATA_BLOB { cbData = input.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DATA_BLOB { cbData = entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref inBlob, "BetterPalette", ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var output = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, output, 0, outBlob.cbData);
                return output;
            }
            finally { LocalFree(outBlob.pbData); }
        }
        finally
        {
            inHandle.Free();
            entHandle.Free();
        }
    }
}
