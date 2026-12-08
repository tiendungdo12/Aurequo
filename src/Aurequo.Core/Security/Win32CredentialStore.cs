using System.Runtime.InteropServices;
using System.Text;

namespace Aurequo.Core.Security;

/// <summary>
/// Represents a credential item retrieved from Windows Credential Manager.
/// </summary>
/// <param name="TargetName">The target credential name.</param>
/// <param name="UserName">The username associated with the credential.</param>
/// <param name="Secret">The secret payload decoded as string.</param>
/// <param name="RawBytes">The raw credential bytes.</param>
/// <param name="LastWritten">Timestamp when credential was last updated.</param>
public record Win32CredentialEntry(
    string TargetName,
    string? UserName,
    string Secret,
    byte[] RawBytes,
    DateTimeOffset LastWritten);

/// <summary>
/// High-performance P/Invoke wrapper for advapi32.dll Credential Management APIs.
/// </summary>
public static class Win32CredentialStore
{
    private const int CRED_TYPE_GENERIC = 1;
    private const int CRED_PERSIST_LOCAL_MACHINE = 2;
    private const int ERROR_NOT_FOUND = 1168;

    /// <summary>
    /// Dedicated Windows Credential Manager target for the optional GitHub Skills PAT.
    /// </summary>
    public const string GitHubSkillsPatTargetName = "Aurequo:Skills:GitHubPat";
    private const string GitHubSkillsPatUserName = "github-skills-pat";
    /// <summary>Dedicated Windows Credential Manager target for the optional GitLab access token.</summary>
    public const string GitLabSkillsTokenTargetName = "Aurequo:Skills:GitLabToken";
    private const string GitLabSkillsTokenUserName = "gitlab-skills-token";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, int reservedFlag, out IntPtr credPointer);

    [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredEnumerate(string? filter, int flags, out uint count, out IntPtr pCredentials);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite([In] ref CREDENTIAL userCredential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, int flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);

    /// <summary>
    /// Reads a generic credential by target name and decodes its blob to string.
    /// Returns null if the credential does not exist.
    /// </summary>
    public static string? ReadCredential(string targetName)
    {
        var bytes = ReadCredentialBytes(targetName);
        return bytes is { Length: > 0 } ? DecodeBlob(bytes) : null;
    }

    /// <summary>
    /// Reads a generic credential by target name and returns raw blob bytes.
    /// </summary>
    public static byte[]? ReadCredentialBytes(string targetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);

        if (!CredRead(targetName, CRED_TYPE_GENERIC, 0, out IntPtr credPtr))
        {
            return null;
        }

        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
            if (cred.CredentialBlobSize == 0 || cred.CredentialBlob == IntPtr.Zero)
            {
                return [];
            }

            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, (int)cred.CredentialBlobSize);
            return bytes;
        }
        finally
        {
            CredFree(credPtr);
        }
    }

    /// <summary>
    /// Enumerates credentials matching an optional filter pattern (e.g. "AIR OpenAI Credentials-*").
    /// </summary>
    public static IReadOnlyList<Win32CredentialEntry> EnumerateCredentials(string? filter = null)
    {
        if (!CredEnumerate(filter, 0, out uint count, out IntPtr pCredentials) || pCredentials == IntPtr.Zero)
        {
            return [];
        }

        var results = new List<Win32CredentialEntry>((int)count);
        try
        {
            for (int i = 0; i < count; i++)
            {
                IntPtr itemPtr = Marshal.ReadIntPtr(pCredentials, i * IntPtr.Size);
                if (itemPtr == IntPtr.Zero) continue;

                var cred = Marshal.PtrToStructure<CREDENTIAL>(itemPtr);
                byte[] bytes = [];
                if (cred.CredentialBlobSize > 0 && cred.CredentialBlob != IntPtr.Zero)
                {
                    bytes = new byte[cred.CredentialBlobSize];
                    Marshal.Copy(cred.CredentialBlob, bytes, 0, (int)cred.CredentialBlobSize);
                }

                long fileTime = ((long)cred.LastWritten.dwHighDateTime << 32) | (uint)cred.LastWritten.dwLowDateTime;
                var lastWritten = fileTime > 0 ? DateTimeOffset.FromFileTime(fileTime) : DateTimeOffset.UtcNow;

                results.Add(new Win32CredentialEntry(
                    cred.TargetName,
                    cred.UserName,
                    DecodeBlob(bytes),
                    bytes,
                    lastWritten));
            }

            return results;
        }
        finally
        {
            CredFree(pCredentials);
        }
    }

    /// <summary>
    /// Writes or updates a generic credential in Windows Credential Manager.
    /// </summary>
    public static bool WriteCredential(string targetName, string? userName, string secret, uint persist = CRED_PERSIST_LOCAL_MACHINE)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentNullException.ThrowIfNull(secret);

        byte[] blob = Encoding.UTF8.GetBytes(secret);
        IntPtr blobPtr = Marshal.AllocHGlobal(blob.Length);

        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);

            var cred = new CREDENTIAL
            {
                Type = CRED_TYPE_GENERIC,
                TargetName = targetName,
                UserName = userName,
                CredentialBlob = blobPtr,
                CredentialBlobSize = (uint)blob.Length,
                Persist = persist,
                Comment = "Managed by Aurequo"
            };

            return CredWrite(ref cred, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    /// <summary>
    /// Deletes a generic credential by target name.
    /// Returns true if deleted or already absent; false on failure.
    /// </summary>
    public static bool DeleteCredential(string targetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        if (CredDelete(targetName, CRED_TYPE_GENERIC, 0))
        {
            return true;
        }

        return Marshal.GetLastWin32Error() == ERROR_NOT_FOUND;
    }

    /// <summary>
    /// Saves or overwrites the optional GitHub Personal Access Token used exclusively by
    /// <c>GitHubSkillsRegistryService</c> under <see cref="GitHubSkillsPatTargetName"/>.
    /// </summary>
    public static bool SaveGitHubSkillsPat(string pat)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pat);
        string trimmed = pat.Trim();

        if (WriteCredential(GitHubSkillsPatTargetName, GitHubSkillsPatUserName, trimmed))
        {
            return true;
        }

        if (ReadCredentialBytes(GitHubSkillsPatTargetName) is not null && DeleteCredential(GitHubSkillsPatTargetName))
        {
            return WriteCredential(GitHubSkillsPatTargetName, GitHubSkillsPatUserName, trimmed);
        }

        return false;
    }

    /// <summary>
    /// Reads the optional GitHub Skills PAT from Windows Credential Manager, or <c>null</c> if unset.
    /// </summary>
    public static string? ReadGitHubSkillsPat()
    {
        string? pat = ReadCredential(GitHubSkillsPatTargetName);
        return string.IsNullOrWhiteSpace(pat) ? null : pat;
    }

    /// <summary>
    /// Deletes the optional GitHub Skills PAT from Windows Credential Manager.
    /// Returns <c>true</c> if deleted or already absent.
    /// </summary>
    public static bool DeleteGitHubSkillsPat()
    {
        return DeleteCredential(GitHubSkillsPatTargetName);
    }

    /// <summary>Saves or overwrites the optional GitLab token in Windows Credential Manager.</summary>
    public static bool SaveGitLabSkillsToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        string trimmed = token.Trim();
        if (WriteCredential(GitLabSkillsTokenTargetName, GitLabSkillsTokenUserName, trimmed))
        {
            return true;
        }

        if (ReadCredentialBytes(GitLabSkillsTokenTargetName) is not null && DeleteCredential(GitLabSkillsTokenTargetName))
        {
            return WriteCredential(GitLabSkillsTokenTargetName, GitLabSkillsTokenUserName, trimmed);
        }

        return false;
    }

    /// <summary>Reads the optional GitLab token from Windows Credential Manager, or <c>null</c> if unset.</summary>
    public static string? ReadGitLabSkillsToken()
    {
        string? token = ReadCredential(GitLabSkillsTokenTargetName);
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    /// <summary>Deletes the optional GitLab token from Windows Credential Manager.</summary>
    public static bool DeleteGitLabSkillsToken() => DeleteCredential(GitLabSkillsTokenTargetName);

    /// <summary>
    /// Intelligently decodes bytes to string (detects UTF-16 LE vs UTF-8).
    /// </summary>
    private static string DecodeBlob(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;

        // Check for Unicode (UTF-16 LE) null bytes alternating pattern or BOM
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        // If alternating odd bytes are 0 and string starts with standard ASCII char, likely UTF-16
        if (bytes.Length >= 4 && bytes[1] == 0 && bytes[3] == 0)
        {
            return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
        }

        // Default: UTF-8 without BOM
        return Encoding.UTF8.GetString(bytes).TrimEnd('\0');
    }
}
