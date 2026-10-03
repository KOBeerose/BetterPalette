// The OS sandbox for extension processes (the Mac's ExtensionSandbox.swift, which uses sandbox-exec): each command's
// Node process runs in its own AppContainer, inside a Job object.
//
// AppContainer (one profile per extension, "BetterPalette.Ext.<name>"):
//   - Files: an AppContainer can only open what grants its SID (or ALL APPLICATION PACKAGES) access. Windows and
//     Program Files grant ALL APPLICATION PACKAGES read; the user profile doesn't, so Documents, Desktop, .ssh,
//     %APPDATA% and BetterPalette's own data (secrets.dat, the clipboard log, settings.json) are out of reach.
//     We grant: read+execute on the pinned Node, the vendored runtime and the extension's own folder; modify on
//     its support folder (environment.supportPath) and assets folder; its temp folder is the container's own.
//   - Network: none, unless the install-time scan found "network" (then internetClient and
//     privateNetworkClientServer). Loopback stays blocked (Windows' AppContainer default).
//   - Registry, other processes' windows, named objects: the container's own namespace only.
// Job object: killed when BetterPalette closes the job (or exits, or crashes), a commit limit per process, no child
// processes unless the scan found child_process, and UI limits (no clipboard: the host brokers Clipboard.*; no
// desktop switching, no system parameters, no ExitWindows, no global atoms).
//
// If an AppContainer can't be made (profile creation refused by policy), the process starts at low integrity in the
// same Job instead and the log says so: that stops writes to the user's files, but not reads (Windows' integrity
// levels are no-write-up only). With Settings' sandboxExtensions off, only the Job applies.

using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BetterPalette.Extensions;

internal sealed class SandboxPolicy
{
    /// <summary>The AppContainer profile name (letters, digits, '.', '-'; at most 64 characters).</summary>
    public required string ContainerName { get; init; }
    /// <summary>In an AppContainer (the default); off: at low integrity, unless LowIntegrity is off too (Job only).</summary>
    public bool AppContainer { get; init; } = true;
    public bool LowIntegrity { get; init; } = true;
    public bool Network { get; init; }
    public bool ChildProcesses { get; init; }
    /// <summary>Read and execute for this container only (the extension's folder).</summary>
    public IReadOnlyList<string> ReadDirs { get; init; } = Array.Empty<string>();
    /// <summary>Modify for this container only (support and assets folders).</summary>
    public IReadOnlyList<string> WriteDirs { get; init; } = Array.Empty<string>();
    /// <summary>Read and execute for every AppContainer (the Node runtime and the vendored manager: shared, read-only).</summary>
    public IReadOnlyList<string> SharedReadDirs { get; init; } = Array.Empty<string>();
    /// <summary>Committed memory per process. Node's workers are capped at 1,000 MB of heap by the manager itself.</summary>
    public long MemoryLimit { get; init; } = 2048L << 20;

    public static string ContainerFor(string extension)
    {
        var clean = new string(extension.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-').ToArray());
        var name = (Settings.IsTestRun ? "BetterPalette.Test." : "BetterPalette.Ext.") + clean;
        return name.Length <= 64 ? name : name[..64];
    }
}

/// <summary>A process started by ExtensionSandbox: its pipes, its Job, and how it was isolated.</summary>
internal sealed class SandboxedProcess : IDisposable
{
    private readonly SafeProcessHandle process;
    private readonly SafeFileHandle job;

    internal SandboxedProcess(SafeProcessHandle process, SafeFileHandle job, int id, string isolation, Stream input, Stream output, Stream error, string? containerSid)
    {
        this.process = process;
        this.job = job;
        Id = id;
        Isolation = isolation;
        Input = input;
        Output = output;
        Error = error;
        ContainerSid = containerSid;
    }

    public int Id { get; }
    /// <summary>"appcontainer", "low integrity" or "job only".</summary>
    public string Isolation { get; }
    public string? ContainerSid { get; }
    public Stream Input { get; }
    public Stream Output { get; }
    public Stream Error { get; }

    // Any thread may ask after another has disposed the handles (Stop on the UI thread, the reader thread at EOF).
    public bool HasExited
    {
        get
        {
            try { return process.IsClosed || ExtensionSandbox.WaitForSingleObject(process, 0) == 0; }
            catch (ObjectDisposedException) { return true; }
        }
    }

    public int ExitCode
    {
        get
        {
            try { return ExtensionSandbox.GetExitCodeProcess(process, out var code) ? (int)code : -1; }
            catch (ObjectDisposedException) { return -1; }
        }
    }

    public bool WaitForExit(int milliseconds)
    {
        try { return process.IsClosed || ExtensionSandbox.WaitForSingleObject(process, (uint)milliseconds) == 0; }
        catch (ObjectDisposedException) { return true; }
    }

    /// <summary>Whether the running process's token really is an AppContainer token (asked from outside, for tests).</summary>
    public bool TokenIsAppContainer()
    {
        try { return ExtensionSandbox.IsAppContainer(process); }
        catch (ObjectDisposedException) { return false; }
    }

    /// <summary>Ends the process (and anything it started) at once.</summary>
    public void Kill()
    {
        try { if (!job.IsClosed) ExtensionSandbox.TerminateJobObject(job, 1); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        try { Input.Dispose(); } catch (IOException) { }
        Kill();
        job.Dispose(); // KILL_ON_JOB_CLOSE
        process.Dispose();
        Output.Dispose();
        Error.Dispose();
    }
}

internal static class ExtensionSandbox
{
    public static readonly SecurityIdentifier AllApplicationPackages = new("S-1-15-2-1");
    private const string InternetClient = "S-1-15-3-1", PrivateNetworkClientServer = "S-1-15-3-3";

    /// <summary>Starts `exe args` with its standard handles on pipes, in the policy's sandbox. `isolationNote`: why it fell
    /// back from an AppContainer, if it did.</summary>
    public static SandboxedProcess Start(string exe, IReadOnlyList<string> args, string workingDirectory, IReadOnlyDictionary<string, string> environment,
                                         SandboxPolicy policy, out string? isolationNote)
    {
        isolationNote = null;
        IntPtr containerSid = IntPtr.Zero;
        string? sidString = null;
        var env = new Dictionary<string, string>(environment, StringComparer.OrdinalIgnoreCase);
        try
        {
            if (policy.AppContainer && !Debug.Contains("noac", StringComparison.Ordinal))
            {
                try
                {
                    containerSid = Profile(policy.ContainerName);
                    var sid = new SecurityIdentifier(containerSid);
                    sidString = sid.Value;
                    foreach (var d in policy.SharedReadDirs)
                    {
                        // A folder we don't own (Node in Program Files) can't be changed, and is usually readable already.
                        try { Grant(d, AllApplicationPackages, FileSystemRights.ReadAndExecute); }
                        catch (UnauthorizedAccessException) { }
                    }
                    foreach (var d in policy.ReadDirs) Grant(d, sid, FileSystemRights.ReadAndExecute);
                    foreach (var d in policy.WriteDirs) Grant(d, sid, FileSystemRights.Modify);
                    // The container's own temp folder (%LOCALAPPDATA%\Packages\<name>\AC\Temp): the only temp it can write.
                    if (GetAppContainerFolderPath(sidString, out var folder) == 0)
                    {
                        var ac = Marshal.PtrToStringUni(folder);
                        Marshal.FreeCoTaskMem(folder);
                        if (!string.IsNullOrEmpty(ac))
                        {
                            var temp = Path.Combine(ac, "Temp");
                            Directory.CreateDirectory(temp);
                            env["TEMP"] = env["TMP"] = temp;
                        }
                    }
                }
                catch (Exception e) when (e is Win32Exception or UnauthorizedAccessException or IOException or InvalidOperationException or ArgumentException)
                {
                    isolationNote = $"no AppContainer ({e.GetType().Name}: {e.Message}): low integrity instead";
                    if (containerSid != IntPtr.Zero) { FreeSid(containerSid); containerSid = IntPtr.Zero; }
                    sidString = null;
                }
            }
            // No AppContainer (not asked for, or it couldn't be made): low integrity, unless that's off too (Job only).
            bool lowIntegrity = containerSid == IntPtr.Zero && (policy.AppContainer || policy.LowIntegrity);
            // Windows denies a low-integrity process files whose DACL names a specific AppContainer (checked: the same file
            // reads fine without that ACE, and with ALL APPLICATION PACKAGES). Folders granted to this extension's container
            // earlier (before its scan found child_process, or before a failed AppContainer start) lose that ACE.
            if (containerSid == IntPtr.Zero) RevokeContainer(policy);
            try
            {
                return Launch(exe, args, workingDirectory, env, policy, containerSid, sidString, lowIntegrity);
            }
            catch (Win32Exception e) when (containerSid != IntPtr.Zero)
            {
                // CreateProcess refused the AppContainer (e.g. the executable isn't readable by it): low integrity instead.
                isolationNote = $"the AppContainer didn't start ({e.Message}, error {e.NativeErrorCode}): low integrity instead";
                return Launch(exe, args, workingDirectory, env, policy, IntPtr.Zero, null, lowIntegrity: true);
            }
        }
        finally
        {
            if (containerSid != IntPtr.Zero) FreeSid(containerSid);
        }
    }

    /// <summary>Creates the AppContainer profile (or finds the existing one) and returns its SID (FreeSid it).</summary>
    private static IntPtr Profile(string name)
    {
        int hr = CreateAppContainerProfile(name, name, "A Raycast extension run by BetterPalette", IntPtr.Zero, 0, out var sid);
        if (hr == unchecked((int)0x800700B7)) // ERROR_ALREADY_EXISTS
        {
            hr = DeriveAppContainerSidFromAppContainerName(name, out sid);
        }
        if (hr != 0) throw new Win32Exception(hr, $"AppContainer profile {name}: 0x{hr:X8}");
        return sid;
    }

    /// <summary>Takes this policy's container's ACEs off its folders, if it has a profile.</summary>
    private static void RevokeContainer(SandboxPolicy policy)
    {
        if (DeriveAppContainerSidFromAppContainerName(policy.ContainerName, out var raw) != 0 || raw == IntPtr.Zero) return;
        SecurityIdentifier sid;
        try { sid = new SecurityIdentifier(raw); }
        finally { FreeSid(raw); }
        foreach (var dir in policy.ReadDirs.Concat(policy.WriteDirs).Where(Directory.Exists))
        {
            try
            {
                var info = new DirectoryInfo(dir);
                var security = info.GetAccessControl(AccessControlSections.Access);
                bool named = security.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(sid));
                if (!named) continue;
                security.PurgeAccessRules(sid);
                info.SetAccessControl(security);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException) { }
        }
    }

    /// <summary>Removes an AppContainer profile and its folder (uninstall, tests).</summary>
    public static void DeleteProfile(string name) => DeleteAppContainerProfile(name);

    /// <summary>Gives `sid` inheritable `rights` on a folder, unless it already has them (explicitly or inherited).</summary>
    public static void Grant(string dir, SecurityIdentifier sid, FileSystemRights rights)
    {
        Directory.CreateDirectory(dir);
        var info = new DirectoryInfo(dir);
        var security = info.GetAccessControl(AccessControlSections.Access);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            // An inherited rule reaches the children too (Windows shows it as an effective ACE without inheritance flags).
            if (rule.IdentityReference.Equals(sid) && rule.AccessControlType == AccessControlType.Allow
                && (rule.FileSystemRights & rights) == rights && (rule.IsInherited || (rule.InheritanceFlags & inherit) == inherit)) return;
        }
        security.AddAccessRule(new FileSystemAccessRule(sid, rights, inherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(security);
    }

    private static SandboxedProcess Launch(string exe, IReadOnlyList<string> args, string cwd, Dictionary<string, string> env, SandboxPolicy policy,
                                           IntPtr containerSid, string? sidString, bool lowIntegrity)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObject");
        var pipes = new List<SafeFileHandle>();
        var allocations = new List<IntPtr>(); // Marshal.AllocHGlobal
        var sids = new List<IntPtr>();        // ConvertStringSidToSid (LocalAlloc)
        IntPtr attributes = IntPtr.Zero;
        SafeFileHandle? token = null;
        try
        {
            ConfigureJob(job, policy);
            // Standard handles: the child's ends inheritable, ours not.
            var (stdinRead, stdinWrite) = Pipe(childEnd: 0);
            var (stdoutRead, stdoutWrite) = Pipe(childEnd: 1);
            var (stderrRead, stderrWrite) = Pipe(childEnd: 1);
            pipes.AddRange(new[] { stdinRead, stdinWrite, stdoutRead, stdoutWrite, stderrRead, stderrWrite });

            // Attributes: only these three handles are inherited; the AppContainer; no child processes unless allowed.
            int count = 1 + (containerSid != IntPtr.Zero ? 1 : 0) + (policy.ChildProcesses || Debug.Contains("nochild", StringComparison.Ordinal) ? 0 : 1);
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, count, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attributes, count, 0, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error(), "InitializeProcThreadAttributeList");

            var handles = Marshal.AllocHGlobal(IntPtr.Size * 3);
            allocations.Add(handles);
            Marshal.WriteIntPtr(handles, 0, stdinRead.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, IntPtr.Size, stdoutWrite.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, IntPtr.Size * 2, stderrWrite.DangerousGetHandle());
            if (!UpdateProcThreadAttribute(attributes, 0, (IntPtr)PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, (IntPtr)(IntPtr.Size * 3), IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "handle list");

            if (containerSid != IntPtr.Zero)
            {
                var caps = new List<string>();
                if (policy.Network) { caps.Add(InternetClient); caps.Add(PrivateNetworkClientServer); }
                IntPtr capArray = IntPtr.Zero;
                if (caps.Count > 0)
                {
                    int entry = Marshal.SizeOf<SID_AND_ATTRIBUTES>();
                    capArray = Marshal.AllocHGlobal(entry * caps.Count);
                    allocations.Add(capArray);
                    for (int i = 0; i < caps.Count; i++)
                    {
                        if (!ConvertStringSidToSidW(caps[i], out var capSid)) throw new Win32Exception(Marshal.GetLastWin32Error(), "capability SID");
                        sids.Add(capSid);
                        Marshal.StructureToPtr(new SID_AND_ATTRIBUTES { Sid = capSid, Attributes = SE_GROUP_ENABLED }, capArray + i * entry, false);
                    }
                }
                var capabilities = new SECURITY_CAPABILITIES { AppContainerSid = containerSid, Capabilities = capArray, CapabilityCount = caps.Count };
                var capsPtr = Marshal.AllocHGlobal(Marshal.SizeOf<SECURITY_CAPABILITIES>());
                allocations.Add(capsPtr);
                Marshal.StructureToPtr(capabilities, capsPtr, false);
                if (!UpdateProcThreadAttribute(attributes, 0, (IntPtr)PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES, capsPtr, (IntPtr)Marshal.SizeOf<SECURITY_CAPABILITIES>(), IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "security capabilities");
            }
            if (!policy.ChildProcesses && !Debug.Contains("nochild", StringComparison.Ordinal))
            {
                var childPolicy = Marshal.AllocHGlobal(4);
                allocations.Add(childPolicy);
                Marshal.WriteInt32(childPolicy, PROCESS_CREATION_CHILD_PROCESS_RESTRICTED);
                if (!UpdateProcThreadAttribute(attributes, 0, (IntPtr)PROC_THREAD_ATTRIBUTE_CHILD_PROCESS_POLICY, childPolicy, (IntPtr)4, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "child process policy");
            }

            var si = new STARTUPINFOEX
            {
                StartupInfo = new STARTUPINFO
                {
                    cb = Marshal.SizeOf<STARTUPINFOEX>(), dwFlags = STARTF_USESTDHANDLES,
                    hStdInput = stdinRead.DangerousGetHandle(), hStdOutput = stdoutWrite.DangerousGetHandle(), hStdError = stderrWrite.DangerousGetHandle(),
                },
                lpAttributeList = attributes,
            };
            var commandLine = new StringBuilder(string.Join(' ', new[] { exe }.Concat(args).Select(Quote)));
            if (lowIntegrity)
            {
                // Its temp folder: %USERPROFILE%\AppData\LocalLow\Temp, which Windows labels low.
                var localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Temp");
                Directory.CreateDirectory(localLow);
                env["TEMP"] = env["TMP"] = localLow;
            }
            var block = Marshal.StringToHGlobalUni(string.Concat(env.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key}={k.Value}\0")) + "\0");
            allocations.Add(block);
            // DETACHED_PROCESS, not CREATE_NO_WINDOW: no console at all. A hidden console still starts a conhost.exe for the
            // process, which the child-process policy and the job's one-process limit refuse, and Node then hangs at startup.
            const uint flags = EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED | DETACHED_PROCESS | CREATE_UNICODE_ENVIRONMENT;
            PROCESS_INFORMATION pi;
            bool ok;
            if (lowIntegrity)
            {
                foreach (var d in policy.WriteDirs) LabelLow(d); // a low-integrity process may only write where the label is low
                token = LowIntegrityToken();
                ok = CreateProcessAsUserW(token, exe, commandLine, IntPtr.Zero, IntPtr.Zero, true, flags, block, cwd, ref si, out pi);
            }
            else
            {
                ok = CreateProcessW(exe, commandLine, IntPtr.Zero, IntPtr.Zero, true, flags, block, cwd, ref si, out pi);
            }
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), $"CreateProcess {Path.GetFileName(exe)}");
            var processHandle = new SafeProcessHandle(pi.hProcess, true);
            if (!AssignProcessToJobObject(job, pi.hProcess))
            {
                int error = Marshal.GetLastWin32Error();
                TerminateProcess(pi.hProcess, 1);
                CloseHandle(pi.hThread);
                processHandle.Dispose();
                throw new Win32Exception(error, "AssignProcessToJobObject");
            }
            ResumeThread(pi.hThread);
            CloseHandle(pi.hThread);
            // The child has its copies now: close ours, so EOF on stdout means the process is gone.
            stdinRead.Dispose();
            stdoutWrite.Dispose();
            stderrWrite.Dispose();
            var isolation = containerSid != IntPtr.Zero ? "appcontainer" : lowIntegrity ? "low integrity" : "job only";
            return new SandboxedProcess(processHandle, job, pi.dwProcessId, isolation,
                new AnonymousPipeClientStream(PipeDirection.Out, new SafePipeHandle(Take(stdinWrite), true)),
                new AnonymousPipeClientStream(PipeDirection.In, new SafePipeHandle(Take(stdoutRead), true)),
                new AnonymousPipeClientStream(PipeDirection.In, new SafePipeHandle(Take(stderrRead), true)),
                sidString);
        }
        catch
        {
            foreach (var p in pipes) p.Dispose();
            job.Dispose();
            throw;
        }
        finally
        {
            if (attributes != IntPtr.Zero) { DeleteProcThreadAttributeList(attributes); Marshal.FreeHGlobal(attributes); }
            foreach (var a in allocations) Marshal.FreeHGlobal(a);
            foreach (var sid in sids) LocalFree(sid);
            token?.Dispose();
        }
    }

    /// <summary>Moves a handle out of its SafeFileHandle (so disposing that doesn't close it).</summary>
    private static IntPtr Take(SafeFileHandle h)
    {
        var raw = h.DangerousGetHandle();
        h.SetHandleAsInvalid();
        return raw;
    }

    private static (SafeFileHandle Read, SafeFileHandle Write) Pipe(int childEnd)
    {
        var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = true };
        if (!CreatePipe(out var read, out var write, ref sa, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe");
        // Our end must not be inherited.
        SetHandleInformation(childEnd == 0 ? write : read, HANDLE_FLAG_INHERIT, 0);
        return (read, write);
    }

    /// <summary>BP_SANDBOX_DEBUG=noui,noac,nochild: switch parts off to find what breaks a launch. Test runs only.</summary>
    private static string Debug => Settings.IsTestRun ? Environment.GetEnvironmentVariable("BP_SANDBOX_DEBUG") ?? "" : "";

    private static void ConfigureJob(SafeFileHandle job, SandboxPolicy policy)
    {
        var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION | JOB_OBJECT_LIMIT_PROCESS_MEMORY
                             | (policy.ChildProcesses ? 0u : JOB_OBJECT_LIMIT_ACTIVE_PROCESS),
                ActiveProcessLimit = 1,
            },
            ProcessMemoryLimit = (UIntPtr)(ulong)policy.MemoryLimit,
        };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "job limits");
        if (Debug.Contains("noui", StringComparison.Ordinal)) return;
        var ui = new JOBOBJECT_BASIC_UI_RESTRICTIONS
        {
            UIRestrictionsClass = JOB_OBJECT_UILIMIT_HANDLES | JOB_OBJECT_UILIMIT_READCLIPBOARD | JOB_OBJECT_UILIMIT_WRITECLIPBOARD | JOB_OBJECT_UILIMIT_SYSTEMPARAMETERS
                                  | JOB_OBJECT_UILIMIT_DISPLAYSETTINGS | JOB_OBJECT_UILIMIT_GLOBALATOMS | JOB_OBJECT_UILIMIT_DESKTOP | JOB_OBJECT_UILIMIT_EXITWINDOWS,
        };
        if (!SetInformationJobObject(job, JobObjectBasicUIRestrictions, ref ui, Marshal.SizeOf<JOBOBJECT_BASIC_UI_RESTRICTIONS>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "job UI limits");
    }

    /// <summary>This process's token, duplicated and lowered to low integrity (S-1-16-4096).</summary>
    private static SafeFileHandle LowIntegrityToken()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_DUPLICATE | TOKEN_QUERY | TOKEN_ADJUST_DEFAULT | TOKEN_ASSIGN_PRIMARY, out var mine))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcessToken");
        using (mine)
        {
            if (!DuplicateTokenEx(mine, TOKEN_DUPLICATE | TOKEN_QUERY | TOKEN_ADJUST_DEFAULT | TOKEN_ASSIGN_PRIMARY, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out var low))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DuplicateTokenEx");
            if (!ConvertStringSidToSidW("S-1-16-4096", out var lowSid)) { low.Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error(), "low integrity SID"); }
            try
            {
                var label = new TOKEN_MANDATORY_LABEL { Label = new SID_AND_ATTRIBUTES { Sid = lowSid, Attributes = SE_GROUP_INTEGRITY } };
                int size = Marshal.SizeOf<TOKEN_MANDATORY_LABEL>() + GetLengthSid(lowSid);
                if (!SetTokenInformation(low, TokenIntegrityLevel, ref label, size)) { low.Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error(), "SetTokenInformation"); }
            }
            finally { LocalFree(lowSid); }
            return low;
        }
    }

    /// <summary>Marks a folder (and what it holds, by inheritance) writable from low integrity: "S:(ML;OICI;NW;;;LW)".</summary>
    private static void LabelLow(string dir)
    {
        Directory.CreateDirectory(dir);
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("S:(ML;OICI;NW;;;LW)", 1, out var sd, out _)) return;
        try
        {
            if (GetSecurityDescriptorSacl(sd, out var present, out var sacl, out _) && present)
                SetNamedSecurityInfoW(dir, 1 /* SE_FILE_OBJECT */, 0x10 /* LABEL_SECURITY_INFORMATION */, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, sacl);
        }
        finally { LocalFree(sd); }
    }

    internal static bool IsAppContainer(SafeProcessHandle process)
    {
        if (!OpenProcessToken(process.DangerousGetHandle(), TOKEN_QUERY, out var token)) return false;
        using (token) return GetTokenInformation(token, TokenIsAppContainer, out int value, 4, out _) && value != 0;
    }

    /// <summary>Windows' command-line quoting (the rules CommandLineToArgvW and the CRT undo).</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { sb.Append('\\', slashes * 2 + 1).Append('"'); slashes = 0; continue; }
            sb.Append('\\', slashes).Append(c);
            slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    // ---- Win32 ----------------------------------------------------------------------------------------------

    private const int PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 0x00020002, PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES = 0x00020009,
        PROC_THREAD_ATTRIBUTE_CHILD_PROCESS_POLICY = 0x0002000E, PROCESS_CREATION_CHILD_PROCESS_RESTRICTED = 0x01;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000, CREATE_SUSPENDED = 0x4, DETACHED_PROCESS = 0x8, CREATE_UNICODE_ENVIRONMENT = 0x400;
    private const int STARTF_USESTDHANDLES = 0x100, HANDLE_FLAG_INHERIT = 1, SE_GROUP_ENABLED = 0x4, SE_GROUP_INTEGRITY = 0x20;
    private const uint JOB_OBJECT_LIMIT_ACTIVE_PROCESS = 0x8, JOB_OBJECT_LIMIT_PROCESS_MEMORY = 0x100, JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION = 0x400,
        JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
    private const uint JOB_OBJECT_UILIMIT_HANDLES = 0x1, JOB_OBJECT_UILIMIT_READCLIPBOARD = 0x2, JOB_OBJECT_UILIMIT_WRITECLIPBOARD = 0x4,
        JOB_OBJECT_UILIMIT_SYSTEMPARAMETERS = 0x8, JOB_OBJECT_UILIMIT_DISPLAYSETTINGS = 0x10, JOB_OBJECT_UILIMIT_GLOBALATOMS = 0x20,
        JOB_OBJECT_UILIMIT_DESKTOP = 0x40, JOB_OBJECT_UILIMIT_EXITWINDOWS = 0x80;
    private const int JobObjectBasicUIRestrictions = 4, JobObjectExtendedLimitInformation = 9, TokenIntegrityLevel = 25, TokenIsAppContainer = 29;
    private const uint TOKEN_ASSIGN_PRIMARY = 0x1, TOKEN_DUPLICATE = 0x2, TOKEN_QUERY = 0x8, TOKEN_ADJUST_DEFAULT = 0x80;

    [StructLayout(LayoutKind.Sequential)]
    private struct SID_AND_ATTRIBUTES { public IntPtr Sid; public int Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_CAPABILITIES { public IntPtr AppContainerSid; public IntPtr Capabilities; public int CapabilityCount; public int Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_MANDATORY_LABEL { public SID_AND_ATTRIBUTES Label; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle; }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_UI_RESTRICTIONS { public uint UIRestrictionsClass; }

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int CreateAppContainerProfile(string name, string displayName, string description, IntPtr capabilities, int capabilityCount, out IntPtr sid);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeleteAppContainerProfile(string name);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int GetAppContainerFolderPath(string sid, out IntPtr path);

    [DllImport("advapi32.dll")]
    private static extern IntPtr FreeSid(IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern int GetLengthSid(IntPtr sid);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSidToSidW(string sid, out IntPtr binary);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, int revision, out IntPtr descriptor, out int size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetSecurityDescriptorSacl(IntPtr descriptor, out bool present, out IntPtr sacl, out bool defaulted);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetNamedSecurityInfoW(string name, int type, int info, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, ref SECURITY_ATTRIBUTES attributes, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(SafeFileHandle handle, int mask, int flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles,
                                              uint flags, IntPtr environment, string currentDirectory, ref STARTUPINFOEX startup, out PROCESS_INFORMATION info);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessAsUserW(SafeFileHandle token, string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
                                                    bool inheritHandles, uint flags, IntPtr environment, string currentDirectory, ref STARTUPINFOEX startup, out PROCESS_INFORMATION info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref JOBOBJECT_BASIC_UI_RESTRICTIONS info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll")]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    internal static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    internal static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeFileHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(SafeFileHandle token, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out SafeFileHandle duplicate);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(SafeFileHandle token, int infoClass, ref TOKEN_MANDATORY_LABEL info, int size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeFileHandle token, int infoClass, out int info, int size, out int returned);
}
