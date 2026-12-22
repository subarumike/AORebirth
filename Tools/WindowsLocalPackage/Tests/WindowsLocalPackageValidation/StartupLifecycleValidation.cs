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
    using System.Net.Sockets;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Text;
    using System.Threading;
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
                ["OWNED_PREFLIGHT_PRECEDES_ALL_STARTS"] = PreflightOrder,
                ["GLOBAL_LIFECYCLE_GUARD_HELD"] = GlobalGuard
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
  try { while(!File.Exists(signal))Thread.Sleep(20); } finally { listener.Stop(); }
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
                Assert(fixture.Child.HasExited && !Connects(), "Constructor recovery followed by Stop left the exact package host running.");
            });
        }

        private static void ForeignListener()
        {
            WithFixture(fixture =>
            {
                var listener = new TcpListener(IPAddress.Loopback, fixturePort);
                listener.Start();
                try { fixture.ExpectForeign(fixture.Controller()); Assert(Connects(), "The foreign listener was interrupted."); }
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

        private static bool Connects()
        {
            try { using (var client = new TcpClient()) { client.Connect(IPAddress.Loopback, fixturePort); return true; } }
            catch (SocketException) { return false; }
        }

        private static string Quote(string text) { return "\"" + text.Replace("\"", "") + "\""; }
        private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

        private sealed class Fixture : IDisposable
        {
            internal readonly string Root;
            internal Process Child;
            internal bool Retain;
            private string signal;
            private readonly List<object> controllers = new List<object>();

            internal Fixture()
            {
                if (Connects()) throw new InvalidOperationException("The selected isolated fixture port is occupied; no existing owner was changed.");
                Root = Path.Combine(fixtureParent, "lifecycle-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(PathOf("runtime"));
                Directory.CreateDirectory(PathOf("logs"));
                Directory.CreateDirectory(PathOf("config"));
                File.Copy(hostTemplate, PathOf("runtime/dotnet.exe"));
                File.WriteAllText(PathOf("config/Config.xml"), "<Config><SQLType>MySql</SQLType><ChatIP>127.0.0.1</ChatIP><ZoneIP>127.0.0.1</ZoneIP><ChatPort>7012</ChatPort><ZonePort>7501</ZonePort><LoginPort>7500</LoginPort><CommPort>6996</CommPort></Config>");
                object state = stateType.GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { Root });
                Call(state, "Save", Root);
            }

            internal string PathOf(string relative) { return Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar)); }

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
                while (!Connects() && !Child.HasExited && timer.ElapsedMilliseconds < 10000) Thread.Sleep(20);
                Assert(!Child.HasExited && Connects(), "The inert owned host did not bind within its ten-second fixture timeout.");
            }

            internal void ExpectRestart(object controller)
            {
                Prepare(controller);
                Assert(Child.HasExited && !Connects(), "The recovered partial package host was left running.");
            }

            internal void ExpectForeign(object controller)
            {
                Exception observed = null;
                try { Prepare(controller); }
                catch (InvalidOperationException error) { observed = error; }
                Assert(observed != null && observed.Message.Contains(fixturePort.ToString()), "An unowned listener did not block before any first launch.");
                Assert(Connects(), "An unowned listener was stopped.");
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

            public void Dispose()
            {
                if (Child != null)
                {
                    if (!Child.HasExited)
                    {
                        File.WriteAllText(signal, "stop");
                        if (!Child.WaitForExit(5000))
                        {
                            Assert(Path.GetFullPath(Child.MainModule.FileName).Equals(PathOf("runtime/dotnet.exe"), StringComparison.OrdinalIgnoreCase), "The fixture child identity changed.");
                            Child.Kill();
                            Assert(Child.WaitForExit(5000), "The exact fixture child did not stop.");
                        }
                    }
                    Child.Dispose();
                }
                foreach (object controller in controllers)
                foreach (object item in (IEnumerable)controllerType.GetField("owned", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller))
                    ((Process)item.GetType().GetField("Process", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(item)).Dispose();
                if (signal != null && !signal.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(signal)) File.Delete(signal);
                if (!Retain && Directory.Exists(Root)) Directory.Delete(Root, true);
            }
        }
    }
}
