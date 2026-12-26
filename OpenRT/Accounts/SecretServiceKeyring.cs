using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace OpenRT.Accounts
{
    /// <summary>
    /// The keyring of a Linux desktop, the Secret Service
    /// (https://specifications.freedesktop.org/secret-service/), which GNOME Keyring, KWallet and KeePassXC answer. It is asked
    /// through the system's libsecret; without that library or a service, nothing is kept.
    /// </summary>
    internal sealed class SecretServiceKeyring : ITokenKeyring
    {
        private const string Secret = "libsecret-1.so.0";
        private const string GLib = "libglib-2.0.so.0";
        // Names the kind of entry; entries are told apart by the address.
        private const string SchemaName = "OpenRT.Session";

        private readonly Action<string> log;
        private readonly Lazy<bool> available = new(() => NativeLibrary.TryLoad(Secret, out _) && NativeLibrary.TryLoad(GLib, out _));

        public SecretServiceKeyring(Action<string> log) => this.log = log;

        public (bool Answers, string? Token) Read(string server)
        {
            bool answers = false;
            string? token = null;
            Ask(server, (schema, attributes) =>
            {
                // Without a service on the bus this is an error; an entry that is not there is null without one.
                IntPtr found = secret_password_lookupv_sync(schema, attributes, IntPtr.Zero, out IntPtr error);
                if (Failed(error)) return;
                answers = true;
                if (found == IntPtr.Zero) return;
                try
                {
                    token = Marshal.PtrToStringUTF8(found);
                }
                finally
                {
                    secret_password_free(found);
                }
            });
            return (answers, token);
        }

        public bool Write(string server, string token)
        {
            bool written = false;
            Ask(server, (schema, attributes) =>
            {
                // "default" is the collection the desktop unlocks with the session.
                int stored = secret_password_storev_sync(schema, attributes, "default", "OpenRT: " + server, token, IntPtr.Zero,
                    out IntPtr error);
                written = !Failed(error) && stored != 0;
            });
            return written;
        }

        public void Delete(string server) => Ask(server, (schema, attributes) =>
        {
            secret_password_clearv_sync(schema, attributes, IntPtr.Zero, out IntPtr error);
            Failed(error);
        });

        // Makes the two tables libsecret takes, of the kinds of the attributes and of their values, for one question.
        private void Ask(string server, Action<IntPtr, IntPtr> question)
        {
            if (!available.Value) return;
            var texts = new List<IntPtr>();
            IntPtr types = IntPtr.Zero, attributes = IntPtr.Zero, schema = IntPtr.Zero;
            try
            {
                IntPtr glib = NativeLibrary.Load(GLib);
                IntPtr hash = NativeLibrary.GetExport(glib, "g_str_hash");
                IntPtr equal = NativeLibrary.GetExport(glib, "g_str_equal");
                types = g_hash_table_new(hash, equal);
                attributes = g_hash_table_new(hash, equal);
                foreach (var (name, value) in new[] { ("application", "openrt"), ("server", server) })
                {
                    texts.Add(Marshal.StringToCoTaskMemUTF8(name));
                    // Zero is SECRET_SCHEMA_ATTRIBUTE_STRING.
                    g_hash_table_insert(types, texts.Last(), IntPtr.Zero);
                    texts.Add(Marshal.StringToCoTaskMemUTF8(value));
                    g_hash_table_insert(attributes, texts[^2], texts[^1]);
                }
                schema = secret_schema_newv(SchemaName, 0, types);
                question(schema, attributes);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                log($"[WARN] ERR_ACCOUNT_KEYRING: the keyring library cannot be used: {ex.GetType().Name}");
            }
            finally
            {
                if (schema != IntPtr.Zero) secret_schema_unref(schema);
                if (types != IntPtr.Zero) g_hash_table_unref(types);
                if (attributes != IntPtr.Zero) g_hash_table_unref(attributes);
                texts.ForEach(Marshal.FreeCoTaskMem);
            }
        }

        // Logs and frees an error of the service. Its message says what the service or the bus did, never what was sent.
        private bool Failed(IntPtr error)
        {
            if (error == IntPtr.Zero) return false;
            string? message = Marshal.PtrToStringUTF8(Marshal.PtrToStructure<GError>(error).Message);
            log($"[WARN] ERR_ACCOUNT_KEYRING: {message?.ReplaceLineEndings(" ")}");
            g_error_free(error);
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GError
        {
            public uint Domain;
            public int Code;
            public IntPtr Message;
        }

        [DllImport(GLib)]
        private static extern IntPtr g_hash_table_new(IntPtr hash, IntPtr equal);

        [DllImport(GLib)]
        private static extern int g_hash_table_insert(IntPtr table, IntPtr key, IntPtr value);

        [DllImport(GLib)]
        private static extern void g_hash_table_unref(IntPtr table);

        [DllImport(GLib)]
        private static extern void g_error_free(IntPtr error);

        [DllImport(Secret)]
        private static extern IntPtr secret_schema_newv([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, IntPtr types);

        [DllImport(Secret)]
        private static extern void secret_schema_unref(IntPtr schema);

        [DllImport(Secret)]
        private static extern int secret_password_storev_sync(IntPtr schema, IntPtr attributes,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string collection, [MarshalAs(UnmanagedType.LPUTF8Str)] string label,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string password, IntPtr cancellable, out IntPtr error);

        [DllImport(Secret)]
        private static extern IntPtr secret_password_lookupv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);

        [DllImport(Secret)]
        private static extern int secret_password_clearv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);

        [DllImport(Secret)]
        private static extern void secret_password_free(IntPtr password);
    }
}
