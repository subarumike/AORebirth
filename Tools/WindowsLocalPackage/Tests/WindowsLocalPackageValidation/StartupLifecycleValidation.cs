namespace AORebirth.WindowsLocalLauncher
{
    using System;
    using System.CodeDom.Compiler;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.NetworkInformation;
    using System.Net.Sockets;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Web.Script.Serialization;
    using System.Xml.Linq;
    using Microsoft.CSharp;

    internal static class StartupLifecycleValidation
    {
        private static Type controllerType;
        private static Type stateType;
        private static string fixtureParent;
        private static string hostTemplate;
        private static int fixturePort;

        internal static int Run(string launcher, string reservedRoot)
        {
            fixtureParent = Path.GetFullPath(reservedRoot);
            Directory.CreateDirectory(fixtureParent);
            controllerType = Assembly.LoadFrom(launcher).GetType("AORebirth.WindowsLocalLauncher.PackageController", true);
            stateType = controllerType.Assembly.GetType("AORebirth.WindowsLocalLauncher.PackageState", true);
            var reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            fixturePort = ((IPEndPoint)reservation.LocalEndpoint).Port;
            reservation.Stop();
            Assert(fixturePort != PackageTopology.DefaultChatPort && !PackageTopology.FixedPorts.Contains(fixturePort),
                "The test fixture must use an isolated ephemeral port.");
            hostTemplate = Path.Combine(fixtureParent, "startup-host-" + Guid.NewGuid().ToString("N") + ".exe");
            BuildHost();
            var tests = new Dictionary<string, Action>
            {
                ["LATE_OWNERSHIP_REFRESH_AND_PARTIAL_RESTART"] = LateOwnership,
                ["RECOVERY_OBSERVATION_DOES_NOT_REWRITE_LEDGER"] = RecoveryDoesNotWrite,
                ["UNRECORDED_EXACT_PACKAGE_HOST_RESTART"] = UnrecordedHost,
                ["UNRECORDED_EXACT_PACKAGE_HOST_CONSTRUCTOR_STOP"] = UnrecordedHostStop,
                ["FOREIGN_LISTENER_PRESERVED"] = ForeignListener,
                ["SAME_HOST_DIFFERENT_DLL_PRESERVED"] = DifferentDll,
                ["SAME_HOST_OUTSIDE_SIGNAL_PRESERVED"] = OutsideSignal,
                ["PREVIOUS_INSTALL_RECORDED_CHAT_STOP"] = () => PreviousServer(true, false),
                ["PREVIOUS_INSTALL_UNRECORDED_CHAT_STOP"] = () => PreviousServer(false, false),
                ["PREVIOUS_INSTALL_CHAT_AND_WORLD_CLEANUP"] = () => PreviousServer(true, true),
                ["ACTIVE_PREVIOUS_INSTALL_PRESERVED"] = ActivePreviousServer,
                ["PREVIOUS_INSTALL_WRONG_DLL_PRESERVED"] = () => PreviousForeign("server/Other/Other.dll", false),
                ["PREVIOUS_INSTALL_OUTSIDE_SIGNAL_PRESERVED"] = () => PreviousForeign(ChatDll, true),
                ["PREVIOUS_INSTALL_MIXED_OWNER_PRESERVED"] = MixedOwners,
                ["PREVIOUS_INSTALL_LOOKALIKE_PRESERVED"] = () => InvalidPreviousManifest(false),
                ["PREVIOUS_INSTALL_CHANGED_PAYLOAD_PRESERVED"] = () => InvalidPreviousManifest(true),
                ["CHAT_PREFERRED_PORT_AVAILABLE"] = () => ChatSelection(false),
                ["CHAT_PORT_COLLISION_FALLBACK_AND_RELOAD"] = () => ChatSelection(true),
                ["OWNED_PREFLIGHT_PRECEDES_ALL_STARTS"] = PreflightOrder,
                ["GLOBAL_LIFECYCLE_GUARD_HELD"] = GlobalGuard,
                ["PREVIOUS_INSTALL_CONNECTED_PLAYER_PRESERVED"] = PreviousPlayerConnected
            };
            int failed = 0;
            try
            {
                foreach (var test in tests)
                {
                    try { test.Value(); Console.WriteLine(test.Key + "=PASS"); }
                    catch (Exception error) { failed++; Console.Error.WriteLine(test.Key + "=FAIL " + error.Message); }
                }
            }
            finally
            {
                File.Delete(hostTemplate);
            }
            Console.WriteLine("STARTUP_LIFECYCLE=" + (failed == 0 ? "PASS" : "FAIL") + " total=" + tests.Count + " failed=" + failed);
            return failed == 0 ? 0 : 1;
        }

        private static void BuildHost()
        {
            const string source = @"using System; using System.IO; using System.Net; using System.Net.Sockets; using System.Threading;
internal static class Host {
 private static int Main(string[] args) {
  string signal=null; for(int i=0;i+1<args.Length;i++) if(args[i]==""/shutdown-file"") signal=args[i+1];
  if(signal==null)return 19;
  int port; if(!int.TryParse(Environment.GetEnvironmentVariable(""LOCAL_FIXTURE_PORT""),out port))return 20;
  var listener=new TcpListener(IPAddress.Loopback,port); listener.Start();
  TcpClient player=null;
  try { while(!File.Exists(signal)) { if(player==null && listener.Pending())player=listener.AcceptTcpClient(); Thread.Sleep(20); } }
  finally { if(player!=null)player.Close(); listener.Stop(); }
  return 0;
 }
}";
            using (var compiler = new CSharpCodeProvider())
            {
                var options = new CompilerParameters(new[] { "System.dll" }, hostTemplate, false)
                {
                    GenerateExecutable = true,
                    CompilerOptions = "/target:winexe /optimize+",
                    TempFiles = new TempFileCollection(fixtureParent, false)
                };
                CompilerResults result = compiler.CompileAssemblyFromSource(options, source);
                if (result.Errors.HasErrors)
                    throw new InvalidOperationException("The small lifecycle host fixture did not compile: "
                        + string.Join(",", result.Errors.Cast<CompilerError>().Where(error => !error.IsWarning).Select(error => error.ErrorNumber)));
            }
        }

        private static void LateOwnership()
        {
            WithFixture(fixture =>
            {
                object observer = fixture.Controller();
                fixture.StartHost(recorded: true);
                fixture.ExpectRestart(observer);
            });
        }

        private static void RecoveryDoesNotWrite()
        {
            WithFixture(fixture =>
            {
                fixture.StartHost(recorded: true);
                using (File.Open(fixture.PathOf("data/owned-processes.xml"), FileMode.Open, FileAccess.Read, FileShare.Read))
                    fixture.Controller();
            });
        }

        private static void UnrecordedHost()
        {
            WithFixture(fixture =>
            {
                fixture.StartHost(recorded: false);
                fixture.ExpectRestart(fixture.Controller());
            });
        }

        private static void UnrecordedHostStop()
        {
            WithFixture(fixture =>
            {
                fixture.StartHost(recorded: false);
                object observer = fixture.Controller();
                bool running = (bool)controllerType.GetProperty("IsRunning", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(observer);
                Assert(running, "A ledgerless exact package host was not visible to the reopened launcher.");
                Call(observer, "Stop");
                Assert(fixture.Child.HasExited && !HasFixtureListener(), "Constructor recovery followed by Stop left the exact package host running.");
            });
        }

        private static void ForeignListener()
        {
            WithFixture(fixture =>
            {
                var listener = new TcpListener(IPAddress.Loopback, fixturePort);
                listener.Start();
                try { fixture.ExpectForeign(fixture.Controller()); Assert(HasFixtureListener(), "The foreign listener was interrupted."); }
                finally { listener.Stop(); }
            });
        }

        private static void DifferentDll()
        {
            WithFixture(fixture =>
            {
                fixture.StartHost(recorded: false, dll: "server/Other/Other.dll");
                fixture.ExpectForeign(fixture.Controller());
                Assert(!fixture.Child.HasExited, "A different DLL hosted by bundled dotnet was stopped.");
            });
        }

        private static void OutsideSignal()
        {
            WithFixture(fixture =>
            {
                fixture.StartHost(recorded: false, outsideSignal: true);
                fixture.ExpectForeign(fixture.Controller());
                Assert(!fixture.Child.HasExited, "A host without a protected package signal was stopped.");
            });
        }

        private const string ChatDll = "server/ChatEngine/ChatEngine.dll";
        private const string WorldDll = "server/WorldEngine/WorldEngine.dll";
        private const BindingFlags InstanceFields = BindingFlags.NonPublic | BindingFlags.Instance;

        private static void WithInstallations(Action<Fixture, Fixture> test)
        {
            WithFixture(previous => WithFixture(current =>
            {
                previous.Install();
                current.Install();
                test(previous, current);
            }));
        }

        private static void PreviousServer(bool recorded, bool includeWorld)
        {
            WithInstallations((previous, current) =>
            {
                previous.StartHost(recorded);
                if (includeWorld)
                {
                    previous.StartWorld();
                }
                string settings = previous.PathOf("data/launcher.xml");
                byte[] original = File.ReadAllBytes(settings);
                Call(current.Controller(), "StopPreviousChatServer", fixturePort);
                Assert(previous.Child.HasExited && previous.Child.ExitCode == 0 && !HasFixtureListener(),
                    "The verified previous chat host did not release its listener cleanly.");
                Assert(!includeWorld || previous.World.HasExited && previous.World.ExitCode == 0,
                    "The previous chat host stopped without its associated World service.");
                Assert(!File.Exists(previous.PathOf("data/owned-processes.xml")) && original.SequenceEqual(File.ReadAllBytes(settings)),
                    "Previous server cleanup left stale ownership or altered the saved installation.");
            });
        }

        private static void ActivePreviousServer()
        {
            WithInstallations((previous, current) =>
            {
                previous.StartHost(recorded: true);
                object controller = current.Controller();
                Type program = controllerType.Assembly.GetType("AORebirth.WindowsLocalLauncher.Program", true);
                string name = (string)program.GetMethod("GlobalLifecycleMutexName", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { previous.Root });
                using (var guard = new Mutex(false, name))
                {
                    Assert(guard.WaitOne(0), "Unable to own the previous installation guard.");
                    try
                    {
                        // A mutex acquired twice on one thread would hide a missing active-window check.
                        Exception failure = null;
                        var competitor = new Thread(() =>
                        {
                            try { previous.ExpectPreviousPreserved(controller); }
                            catch (Exception error) { failure = error; }
                        });
                        competitor.Start();
                        Assert(competitor.Join(10000), "The fresh launcher waited for an active server instead of leaving it alone.");
                        if (failure != null)
                            throw failure;
                    }
                    finally { guard.ReleaseMutex(); }
                }
            });
        }

        private static void PreviousForeign(string dll, bool outsideSignal)
        {
            WithInstallations((previous, current) =>
            {
                previous.StartHost(recorded: false, dll: dll, outsideSignal: outsideSignal);
                previous.ExpectPreviousPreserved(current.Controller());
            });
        }

        private static void PreviousPlayerConnected()
        {
            WithInstallations((previous, current) =>
            {
                previous.StartHost(recorded: true);
                MethodInfo read = controllerType.GetMethod("ReadListenerOwners", BindingFlags.NonPublic | BindingFlags.Static);
                var owners = (IDictionary<int, int>)read.Invoke(null, new object[] { new[] { fixturePort } });
                Assert(owners[fixturePort] == previous.Child.Id, "The isolated chat listener is not owned by the fixture.");
                using (var player = new TcpClient())
                {
                    player.Connect(IPAddress.Loopback, fixturePort);
                    Assert(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections().Any(connection =>
                        connection.LocalEndPoint.Port == fixturePort && connection.RemoteEndPoint.Equals(player.Client.LocalEndPoint)
                        && connection.State == TcpState.Established), "The player fixture did not establish a chat connection.");
                    previous.ExpectPreviousPreserved(current.Controller());
                }
            });
        }

        private static void MixedOwners()
        {
            WithFixture(other => WithInstallations((previous, current) =>
            {
                other.Install();
                previous.StartHost(recorded: true);
                other.StartWorld();
                string path = previous.PathOf("data/owned-processes.xml");
                XElement ledger = XElement.Load(path);
                ledger.Add(XElement.Load(other.PathOf("data/owned-processes.xml")).Element("Process"));
                ledger.Save(path);
                previous.ExpectPreviousPreserved(current.Controller());
                Assert(!other.World.HasExited, "A mixed ownership file allowed one installation to stop another's World service.");
            }));
        }

        private static void InvalidPreviousManifest(bool tampered)
        {
            WithInstallations((previous, current) =>
            {
                previous.StartHost(recorded: true);
                if (tampered)
                {
                    // Preserve length, so a size-only comparison cannot pass.
                    string path = previous.PathOf(ChatDll);
                    byte[] bytes = File.ReadAllBytes(path);
                    bytes[0] ^= 1;
                    File.WriteAllBytes(path, bytes);
                }
                else
                {
                    File.Delete(previous.PathOf("package-manifest.json"));
                }
                previous.ExpectPreviousPreserved(current.Controller());
            });
        }

        private static void ChatSelection(bool occupied)
        {
            WithFixture(fixture =>
            {
                object controller = fixture.Controller();
                Call(controller, "InitializeUserFiles");
                string path = fixture.PathOf("data/config/Config.xml");
                XElement config = XElement.Load(path);
                config.Add(new XElement("LocalTestSetting", "keep"));
                config.Save(path);
                byte[] original = File.ReadAllBytes(path);
                var foreign = new TcpListener(IPAddress.Loopback, fixturePort);
                if (occupied)
                {
                    foreign.Start();
                }
                try
                {
                    Call(controller, "StopPreviousChatServer", fixturePort);
                    int selected;
                    using (var reservation = (Socket)Call(controller, "SelectChatPort", fixturePort))
                    {
                        object state = controllerType.GetField("state", InstanceFields).GetValue(controller);
                        FieldInfo chat = stateType.GetField("ChatPort", InstanceFields);
                        selected = (int)chat.GetValue(state);
                        Assert(selected >= 1024 && selected <= 65535 && !PackageTopology.FixedPorts.Contains(selected)
                            && selected != PackageTopology.DefaultChatPort && (occupied ? selected != fixturePort : selected == fixturePort),
                            "The launcher selected the wrong chat port.");
                        Assert(reservation.ExclusiveAddressUse && reservation.LocalEndPoint.Equals(new IPEndPoint(IPAddress.Loopback, selected))
                            && !IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Equals(reservation.LocalEndPoint)),
                            "Chat needs an exclusive reservation that does not listen before the engine starts.");
                        Assert((int)chat.GetValue(fixture.LoadState()) == selected, "Reopening the launcher lost the selected chat port.");
                        var environment = (IDictionary<string, string>)Call(controller, "BaseEnvironment");
                        XElement effective = XElement.Load(environment["AO_REBIRTH_CONFIG_PATH"]);
                        config.Element("ChatPort").Value = selected.ToString();
                        Assert(XNode.DeepEquals(config, effective) && File.ReadAllBytes(path).SequenceEqual(original),
                            "The effective chat port does not match launcher state, or the player's local configuration changed.");
                        var launches = new Dictionary<string, int[]>();
                        PackageTopology.StartEngines(launches.Add, selected);
                        Assert(launches["ChatEngine"].Single() == selected && PackageTopology.Ports("ChatEngine", 3308, selected).Single() == selected,
                            "Startup and readiness did not use the selected chat port.");
                        FieldInfo database = stateType.GetField("DatabasePort", InstanceFields);
                        database.SetValue(state, selected);
                        Call(controller, "SelectDatabasePort");
                        Assert((int)database.GetValue(state) != selected, "Database setup selected the reserved chat port.");
                    }
                    Assert(!occupied || foreign.Server.IsBound && HasFixtureListener(), "Selecting a fallback interrupted the foreign listener.");
                    var available = new TcpListener(IPAddress.Loopback, selected) { ExclusiveAddressUse = true };
                    try { available.Start(); }
                    finally { available.Stop(); }
                }
                finally { foreign.Stop(); }
            });
        }

        private static void GlobalGuard()
        {
            Type program = controllerType.Assembly.GetType("AORebirth.WindowsLocalLauncher.Program", true);
            MethodInfo acquire = program.GetMethod("TryAcquireLifecycleGuard", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo name = program.GetMethod("GlobalLifecycleMutexName", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(acquire != null && name != null, "The cross-session lifecycle guard is absent.");
            using (var fixture = new Fixture())
            using (var guard = (IDisposable)acquire.Invoke(null, new object[] { fixture.Root }))
            {
                Assert(guard != null, "The fixture could not acquire the lifecycle guard.");
                string globalName = (string)name.Invoke(null, new object[] { fixture.Root });
                Assert(globalName.StartsWith("Global\\", StringComparison.Ordinal), "The lifecycle mutex is session-local.");
                bool acquired = true;
                Exception failure = null;
                var competitor = new Thread(() =>
                {
                    try
                    {
                        using (var mutex = Mutex.OpenExisting(globalName))
                        {
                            acquired = mutex.WaitOne(0);
                            if (acquired) mutex.ReleaseMutex();
                        }
                    }
                    catch (Exception error) { failure = error; }
                });
                competitor.Start();
                Assert(competitor.Join(5000), "The bounded guard observation did not finish.");
                Assert(failure == null && !acquired, "The launcher did not retain the cross-session mutex.");
            }
        }

        private static void PreflightOrder()
        {
            MethodInfo start = controllerType.GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo prepare = controllerType.GetMethod("PrepareStartup", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert(prepare != null, "The owned startup preflight is absent.");
            string[] calls = CalledMethods(start).ToArray();
            int preflight = Array.IndexOf(calls, "PrepareStartup");
            Assert(preflight >= 0 && preflight < Array.IndexOf(calls, "StartDatabase")
                && preflight < Array.IndexOf(calls, "StartEngines"), "An actual service launch precedes owned startup preflight.");
            int previous = Array.IndexOf(calls, "StopPreviousChatServer");
            int select = Array.IndexOf(calls, "SelectChatPort");
            Assert(!PackageTopology.FixedPorts.Contains(PackageTopology.DefaultChatPort)
                && previous >= 0 && previous < preflight && preflight < select && select < Array.IndexOf(calls, "SelectDatabasePort"),
                "Chat recovery or fallback is missing, or the fixed-port gate still rejects chat.");
            Assert(!CalledMethods(prepare).Any(name => new[] { "Launch", "NewProcess", "StartEngine", "StartEngines", "StartDatabase", "RunExecutable", "RunDotnet" }.Contains(name)), "Owned preflight launches a process.");
        }

        private static IEnumerable<string> CalledMethods(MethodInfo method)
        {
            var codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.FieldType == typeof(OpCode))
                .Select(field => (OpCode)field.GetValue(null)).ToDictionary(code => unchecked((ushort)code.Value));
            byte[] il = method.GetMethodBody().GetILAsByteArray();
            for (int position = 0; position < il.Length;)
            {
                ushort value = il[position++];
                if (value == 0xFE) value = (ushort)(0xFE00 | il[position++]);
                OpCode code = codes[value];
                if (code.OperandType == OperandType.InlineMethod && (code == OpCodes.Call || code == OpCodes.Callvirt))
                    yield return method.Module.ResolveMethod(BitConverter.ToInt32(il, position)).Name;
                switch (code.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: position++; break;
                    case OperandType.InlineVar: position += 2; break;
                    case OperandType.InlineI8: case OperandType.InlineR: position += 8; break;
                    case OperandType.InlineSwitch: position += 4 + 4 * BitConverter.ToInt32(il, position); break;
                    default: position += 4; break;
                }
            }
        }

        private static void WithFixture(Action<Fixture> test)
        {
            using (var fixture = new Fixture())
            {
                try { test(fixture); }
                catch { fixture.Retain = true; Console.Error.WriteLine("RETAINED_STARTUP_FIXTURE=" + fixture.Root); throw; }
            }
        }

        private static object Call(object target, string name, params object[] args)
        {
            try { return target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args); }
            catch (TargetInvocationException error) { throw error.InnerException; }
        }

        private static bool HasFixtureListener()
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Any(endpoint => endpoint.Port == fixturePort && endpoint.Address.Equals(IPAddress.Loopback));
        }

        private static string Quote(string text) { return "\"" + text.Replace("\"", "") + "\""; }
        private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

        private sealed class Fixture : IDisposable
        {
            internal readonly string Root;
            internal Process Child;
            internal Process World;
            internal bool Retain;
            private string signal;
            private string worldSignal;
            private readonly List<object> controllers = new List<object>();

            internal Fixture()
            {
                if (HasFixtureListener()) throw new InvalidOperationException("The selected isolated fixture port is occupied; no existing owner was changed.");
                Root = Path.Combine(fixtureParent, "lifecycle-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(PathOf("runtime"));
                Directory.CreateDirectory(PathOf("logs"));
                Directory.CreateDirectory(PathOf("config"));
                File.Copy(hostTemplate, PathOf("runtime/dotnet.exe"));
                File.WriteAllText(PathOf("config/Config.xml"), "<Config><SQLType>MySql</SQLType><ChatIP>127.0.0.1</ChatIP><ZoneIP>127.0.0.1</ZoneIP><ChatPort>7012</ChatPort><ZonePort>7501</ZonePort><LoginPort>7500</LoginPort><CommPort>6996</CommPort></Config>");
                Call(LoadState(), "Save", Root);
            }

            internal string PathOf(string relative) { return Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar)); }

            internal object LoadState()
            {
                return stateType.GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { Root });
            }

            internal void Install()
            {
                object state = LoadState();
                stateType.GetField("SetupComplete", InstanceFields).SetValue(state, true);
                stateType.GetField("OwnsDataDirectory", InstanceFields).SetValue(state, true);
                stateType.GetField("ChatPort", InstanceFields).SetValue(state, fixturePort);
                Call(state, "Save", Root);
                File.Copy(controllerType.Assembly.Location, PathOf("AORebirth.exe"));
                foreach (string dll in new[] { ChatDll, WorldDll })
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(PathOf(dll)));
                    File.WriteAllText(PathOf(dll), "inert lifecycle fixture");
                }
                var files = new[] { "AORebirth.exe", "runtime/dotnet.exe", ChatDll, WorldDll }.Select(path =>
                {
                    using (var algorithm = SHA256.Create())
                    using (var stream = File.OpenRead(PathOf(path)))
                    {
                        string sha256 = BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                        return new { path, length = stream.Length, sha256 };
                    }
                }).ToArray();
                File.WriteAllText(PathOf("package-manifest.json"),
                    new JavaScriptSerializer().Serialize(new { schemaVersion = 2, architecture = "win-x64", files }));
            }

            internal void StartWorld()
            {
                worldSignal = PathOf("data/stop-WorldEngine-" + Guid.NewGuid().ToString("N") + ".signal");
                string arguments = Quote(PathOf(WorldDll)) + " /autostart /headless /shutdown-file " + Quote(worldSignal);
                object owner = Call(Controller(), "Launch", "WorldEngine", "runtime/dotnet.exe", arguments, worldSignal,
                    new Dictionary<string, string> { ["LOCAL_FIXTURE_PORT"] = "0" });
                World = (Process)owner.GetType().GetField("Process", InstanceFields).GetValue(owner);
                Assert(!World.HasExited, "The inert companion host exited before the test.");
            }

            internal void ExpectPreviousPreserved(object current)
            {
                string path = PathOf("data/owned-processes.xml");
                string ledger = File.Exists(path) ? File.ReadAllText(path) : null;
                Call(current, "StopPreviousChatServer", fixturePort);
                Assert(!Child.HasExited && HasFixtureListener() && !File.Exists(signal),
                    "A fresh launcher interfered with a host it did not own.");
                Assert(ledger == (File.Exists(path) ? File.ReadAllText(path) : null), "An unverified ownership file was changed.");
            }

            internal object Controller()
            {
                object value;
                try { value = Activator.CreateInstance(controllerType, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { Root, new Action<string>(_ => { }) }, null); }
                catch (TargetInvocationException error) { throw error.InnerException; }
                // Inventory behavior has its own fixtures. These cases exercise the
                // actual ownership/startup path with tiny deliberately inert hosts.
                controllerType.GetField("verified", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(value, true);
                controllers.Add(value);
                return value;
            }

            internal void StartHost(bool recorded, string dll = "server/ChatEngine/ChatEngine.dll", bool outsideSignal = false)
            {
                string assembly = PathOf(dll);
                Directory.CreateDirectory(Path.GetDirectoryName(assembly));
                File.WriteAllText(assembly, "inert lifecycle fixture");
                signal = outsideSignal ? Path.Combine(fixtureParent, "outside-" + Guid.NewGuid().ToString("N") + ".signal")
                    : PathOf("data/stop-ChatEngine-" + Guid.NewGuid().ToString("N") + ".signal");
                string arguments = Quote(assembly) + " /autostart /headless /shutdown-file " + Quote(signal);
                if (recorded)
                {
                    object owner = Call(Controller(), "Launch", "ChatEngine", "runtime/dotnet.exe", arguments, signal,
                        new Dictionary<string, string> { ["LOCAL_FIXTURE_PORT"] = fixturePort.ToString() });
                    Child = (Process)owner.GetType().GetField("Process", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
                }
                else
                {
                    var start = new ProcessStartInfo(PathOf("runtime/dotnet.exe"), arguments) { UseShellExecute = false, CreateNoWindow = true };
                    start.EnvironmentVariables["LOCAL_FIXTURE_PORT"] = fixturePort.ToString();
                    Child = Process.Start(start);
                }
                var timer = Stopwatch.StartNew();
                while (!HasFixtureListener() && !Child.HasExited && timer.ElapsedMilliseconds < 10000) Thread.Sleep(20);
                Assert(!Child.HasExited && HasFixtureListener(), "The inert owned host did not bind within its ten-second fixture timeout.");
            }

            internal void ExpectRestart(object controller)
            {
                Prepare(controller);
                Assert(Child.HasExited && !HasFixtureListener(), "The recovered partial package host was left running.");
            }

            internal void ExpectForeign(object controller)
            {
                Exception observed = null;
                try { Prepare(controller); }
                catch (InvalidOperationException error) { observed = error; }
                Assert(observed != null && observed.Message.Contains(fixturePort.ToString()), "An unowned listener did not block before any first launch.");
                Assert(HasFixtureListener(), "An unowned listener was stopped.");
            }

            private static void Prepare(object controller)
            {
                if (controllerType.GetMethod("PrepareStartup", BindingFlags.Instance | BindingFlags.NonPublic) != null)
                {
                    Assert(!(bool)Call(controller, "PrepareStartup", new[] { fixturePort }), "The partial fixture unexpectedly reported a complete server.");
                    return;
                }
                // The original Start calls this exact global port gate without
                // refreshing ownership. Use isolated ports to reproduce that
                // ordering defect without touching a developer's live engines.
                try { controllerType.GetMethod("RequireFreePorts", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { new[] { fixturePort } }); }
                catch (TargetInvocationException error) { throw error.InnerException; }
            }

            private void StopChild(Process child, string shutdownFile)
            {
                if (child == null)
                    return;
                if (!child.HasExited)
                {
                    File.WriteAllText(shutdownFile, "stop");
                    if (!child.WaitForExit(5000))
                    {
                        Assert(Path.GetFullPath(child.MainModule.FileName).Equals(PathOf("runtime/dotnet.exe"), StringComparison.OrdinalIgnoreCase), "The fixture child identity changed.");
                        child.Kill();
                        Assert(child.WaitForExit(5000), "The exact fixture child did not stop.");
                    }
                }
                child.Dispose();
            }

            public void Dispose()
            {
                try { StopChild(Child, signal); }
                finally { StopChild(World, worldSignal); }
                foreach (object controller in controllers)
                foreach (object item in (IEnumerable)controllerType.GetField("owned", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller))
                    ((Process)item.GetType().GetField("Process", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(item)).Dispose();
                if (signal != null && !signal.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(signal)) File.Delete(signal);
                if (!Retain && Directory.Exists(Root)) Directory.Delete(Root, true);
            }
        }
    }
}
