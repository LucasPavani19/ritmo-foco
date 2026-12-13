using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace RitmoFoco {
    // The ordinary UI owns a single local connection for the lifetime of its window.
    internal sealed class Autorizacao : IDisposable {
        const int MaxRequest = 4096;
        readonly NamedPipeServerStream pipe;
        Autorizacao(NamedPipeServerStream connection) { pipe = connection; }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint processId);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint processId);

        public static Autorizacao Open() {
            string token = Guid.NewGuid().ToString("N");
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            using (var identity = WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            var server = new NamedPipeServerStream("RitmoFoco-" + token, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, acl);
            try {
                var waiting = server.BeginWaitForConnection(null, null);
                int parentId;
                using (var parent = Process.GetCurrentProcess()) parentId = parent.Id;
                var info = new ProcessStartInfo(Application.ExecutablePath, "--auxiliar " + token + " " + parentId.ToString(CultureInfo.InvariantCulture)) {
                    UseShellExecute = true, Verb = "runas"
                };
                using (var child = Process.Start(info)) {
                    if (!waiting.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(20)))
                        throw new IOException("O auxiliar não respondeu. Feche e abra o Ritmo Foco novamente.");
                    server.EndWaitForConnection(waiting);
                    uint actual;
                    if (!GetNamedPipeClientProcessId(server.SafePipeHandle, out actual) || actual != child.Id)
                        throw new IOException("Não foi possível confirmar a identidade do auxiliar.");
                }
                return new Autorizacao(server);
            } catch { server.Dispose(); throw; }
        }

        public int Apply(Session session, SiteAction operation) {
            string verb = operation == SiteAction.GuidedStart ? "--testar" :
                operation == SiteAction.Start ? "--iniciar" : operation == SiteAction.Add ? "--adicionar" :
                operation == SiteAction.Extend ? "--estender" : "--liberar";
            string request = verb + " " + session.Id;
            if (operation == SiteAction.Start) request += " " + session.End.Ticks.ToString(CultureInfo.InvariantCulture);
            if (operation == SiteAction.Start || operation == SiteAction.Add) request += " " + string.Join(",", session.Sites);
            if (operation == SiteAction.Extend) request += " " + session.ExtensionMinutes.ToString(CultureInfo.InvariantCulture);
            byte[] data = Encoding.ASCII.GetBytes(request);
            using (var writer = new BinaryWriter(pipe, Encoding.ASCII, true))
            using (var reader = new BinaryReader(pipe, Encoding.ASCII, true)) {
                writer.Write(data.Length); writer.Write(data); writer.Flush();
                return reader.ReadInt32();
            }
        }

        public static int Run(string[] args) {
            Guid token;
            int parentId;
            if (args.Length != 3 || args[0] != "--auxiliar" || !Guid.TryParseExact(args[1], "N", out token)
                || !int.TryParse(args[2], out parentId) || parentId <= 0) return 10;
            using (var identity = WindowsIdentity.GetCurrent())
                if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 10;
            using (var client = new NamedPipeClientStream(".", "RitmoFoco-" + token.ToString("N"), PipeDirection.InOut,
                    PipeOptions.None, TokenImpersonationLevel.Identification)) {
                client.Connect(10000);
                uint actual;
                if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out actual) || actual != parentId) return 10;
                using (var parent = Process.GetProcessById(parentId))
                    if (!string.Equals(parent.MainModule.FileName, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) return 10;
                using (var reader = new BinaryReader(client, Encoding.ASCII, true))
                using (var writer = new BinaryWriter(client, Encoding.ASCII, true))
                    return Serve(reader, writer, argsFromUi => argsFromUi[0] == "--recuperar" ? 10 : Session.Change(argsFromUi));
            }
        }

        internal static int Serve(BinaryReader reader, BinaryWriter writer, Func<string[],int> change) {
            while (true) {
                int size;
                try { size = reader.ReadInt32(); } catch (EndOfStreamException) { return 0; }
                if (size < 1 || size > MaxRequest) return 10;
                byte[] data = reader.ReadBytes(size);
                if (data.Length != size) return 10;
                int result;
                try { result = change(Encoding.ASCII.GetString(data).Split(' ')); } catch { result = 10; }
                writer.Write(result); writer.Flush();
            }
        }

        public void Dispose() { pipe.Dispose(); }
    }
}
