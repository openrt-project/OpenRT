using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenRT.Accounts
{
    /// <summary>
    /// The keyring of Windows, the generic credentials of the Credential Manager
    /// (https://learn.microsoft.com/windows/win32/api/wincred/). A credential stays on this computer, for this user.
    /// </summary>
    internal sealed class CredentialManagerKeyring : ITokenKeyring
    {
        private const uint Generic = 1;
        private const uint LocalMachine = 2;
        private const int NotFound = 1168;
        // ERROR_NO_SUCH_LOGON_SESSION: a session that came over a network has no credentials.
        private const int NoSession = 1312;
        // CRED_MAX_CREDENTIAL_BLOB_SIZE.
        private const int MaxBytes = 5 * 512;

        private readonly Action<string> log;

        public CredentialManagerKeyring(Action<string> log) => this.log = log;

        public (bool Answers, string? Token) Read(string server)
        {
            if (!CredReadW(Target(server), Generic, 0, out IntPtr found))
            {
                int error = Marshal.GetLastWin32Error();
                Report("read", error);
                return (error != NoSession, null);
            }
            try
            {
                var credential = Marshal.PtrToStructure<Credential>(found);
                if (credential.BlobSize is 0 or > MaxBytes) return (true, null);
                var bytes = new byte[credential.BlobSize];
                Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
                return (true, Encoding.UTF8.GetString(bytes));
            }
            finally
            {
                CredFree(found);
            }
        }

        public bool Write(string server, string token)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(token);
            if (bytes.Length > MaxBytes) return false;
            IntPtr target = Marshal.StringToHGlobalUni(Target(server));
            IntPtr user = Marshal.StringToHGlobalUni("OpenRT");
            IntPtr blob = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var credential = new Credential
                {
                    Type = Generic,
                    TargetName = target,
                    BlobSize = (uint)bytes.Length,
                    Blob = blob,
                    Persist = LocalMachine,
                    UserName = user
                };
                if (CredWriteW(ref credential, 0)) return true;
                Report("write", Marshal.GetLastWin32Error());
                return false;
            }
            finally
            {
                // The token does not stay behind in freed memory.
                Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
                Marshal.FreeHGlobal(blob);
                Marshal.FreeHGlobal(user);
                Marshal.FreeHGlobal(target);
            }
        }

        public void Delete(string server)
        {
            if (!CredDeleteW(Target(server), Generic, 0)) Report("delete", Marshal.GetLastWin32Error());
        }

        private static string Target(string server) => "OpenRT:" + server;

        private void Report(string what, int error)
        {
            if (error != NotFound) log($"[WARN] ERR_ACCOUNT_KEYRING: Windows could not {what} the credential, error {error}");
        }

        // CREDENTIALW of wincred.h.
        [StructLayout(LayoutKind.Sequential)]
        private struct Credential
        {
            public uint Flags;
            public uint Type;
            public IntPtr TargetName;
            public IntPtr Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint BlobSize;
            public IntPtr Blob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public IntPtr TargetAlias;
            public IntPtr UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CredWriteW(ref Credential credential, uint flags);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDeleteW(string target, uint type, uint flags);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);
    }
}
