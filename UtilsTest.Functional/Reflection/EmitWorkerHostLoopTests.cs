using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Utils.Reflection;
using Utils.Reflection.Reflection.Emit;

namespace UtilsTest.Reflection;

/// <summary>
/// Interface used to drive <see cref="EmitWorkerHost"/> against a real native DLL
/// (<c>kernel32.dll</c>), exercising the same code path an isolated Emit worker process runs.
/// </summary>
public interface IKernel32ProcessId : IDisposable
{
    /// <summary>Maps to the Win32 <c>GetCurrentProcessId</c> export.</summary>
    [External("GetCurrentProcessId")]
    uint GetCurrentProcessId();
}

/// <summary>
/// A second, distinct interface (different native export) used alongside
/// <see cref="IKernel32ProcessId"/> to verify that a single worker holding several loaded interfaces
/// (see <see cref="EmitWorkerPool"/>) routes each <see cref="WorkerRequestKind.Call"/> to the right one
/// by handle, instead of picking whichever was loaded most recently.
/// </summary>
public interface IKernel32TickCount : IDisposable
{
    /// <summary>Maps to the Win32 <c>GetTickCount</c> export.</summary>
    [External("GetTickCount")]
    uint GetTickCount();
}

/// <summary>
/// Interface exercising a native call slow enough to make concurrent execution of two calls
/// observable in a test (<c>Sleep</c>), used to verify <see cref="EmitWorkerHost.Run"/> genuinely
/// dispatches requests to the thread pool instead of handling them one at a time.
/// </summary>
public interface IKernel32Sleep : IDisposable
{
    /// <summary>Maps to the Win32 <c>Sleep</c> export.</summary>
    [External("Sleep")]
    void Sleep(uint milliseconds);
}

/// <summary>
/// Exercises <see cref="EmitWorkerHost.Run"/> end-to-end (Load, Call, Unload, Shutdown) against a real
/// native DLL, without spawning a second OS process. Drives the worker through an in-memory,
/// interactive request/response channel (<see cref="LineQueueTextReader"/>/<see cref="LineQueueTextWriter"/>)
/// rather than a pre-scripted <see cref="StringReader"/>: since <see cref="EmitWorkerHost.Run"/>
/// dispatches each request to the thread pool instead of handling it inline (item 34), a static script
/// cannot express "wait for this Load's response before sending a Call that depends on its handle" —
/// exactly what a real host (<see cref="EmitWorkerProcess"/>) does. Spawning the actual worker process
/// is out of scope for automated tests here, consistent with how
/// <c>PluginWorkerProcessContainairisationTests</c> only exercises the launch mechanics rather than a
/// full round trip through a second process.
/// </summary>
[TestClass]
public class EmitWorkerHostLoopTests
{
    /// <summary>
    /// A <see cref="TextReader"/> backed by a blocking queue: <see cref="ReadLine"/> blocks until a
    /// line is enqueued (or <see cref="Complete"/> is called), letting a test feed
    /// <see cref="EmitWorkerHost.Run"/> requests one at a time, interactively, from another thread —
    /// exactly like a real named pipe, but entirely in-memory.
    /// </summary>
    private sealed class LineQueueTextReader : TextReader
    {
        private readonly BlockingCollection<string?> lines = new();
        private string? _currentLine;
        private int _currentPos;

        public void Enqueue(string line) => lines.Add(line);

        /// <summary>Signals end of input: the next <see cref="Read"/> call returns <c>-1</c>.</summary>
        public void Complete() => lines.Add(null);

        // ReadLine() is kept for compatibility but is not called by ProtocolFraming.ReadBoundedLine.
        public override string? ReadLine() => lines.Take();

        public override int Read()
        {
            if (_currentLine is not null)
            {
                if (_currentPos < _currentLine.Length)
                    return _currentLine[_currentPos++];

                // Line exhausted — emit the newline terminator, then clear the buffer.
                _currentLine = null;
                _currentPos = 0;
                return '\n';
            }

            string? next = lines.Take();
            if (next is null) return -1;

            if (next.Length == 0) return '\n';

            _currentLine = next;
            _currentPos = 1;
            return next[0];
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lines.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// A <see cref="TextWriter"/> backed by a blocking queue: each <see cref="WriteLine(string?)"/> call
    /// enqueues the line, and a test can <see cref="TakeResponse"/> to block until a specific response
    /// (matched by <see cref="WorkerResponse.Id"/>) is available, regardless of the order responses
    /// actually arrive in (not guaranteed under concurrent dispatch — see the class remarks).
    /// </summary>
    private sealed class LineQueueTextWriter : TextWriter
    {
        private readonly BlockingCollection<string> lines = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value) => lines.Add(value ?? string.Empty);

        /// <summary>Blocks until the response with the given id has been written, then returns it.</summary>
        public WorkerResponse TakeResponse(int id, TimeSpan timeout)
        {
            var deadline = Stopwatch.StartNew();
            while (deadline.Elapsed < timeout)
            {
                TimeSpan remaining = timeout - deadline.Elapsed;
                if (remaining <= TimeSpan.Zero || !lines.TryTake(out string? line, remaining))
                {
                    break;
                }

                var response = JsonSerializer.Deserialize<WorkerResponse>(line)!;
                if (response.Id == id)
                {
                    return response;
                }

                // Not the response this call is waiting for (another concurrently in-flight request's
                // response arrived first) — put it back for whichever TakeResponse call is waiting on it.
                lines.Add(line);
            }

            throw new TimeoutException($"No response with id {id} arrived within {timeout}.");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lines.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Finds the worker-assigned private method ID for a given method name in a Load response's
    /// descriptor table. The protocol now uses stable private IDs instead of metadata tokens so
    /// method identity is preserved across modules (item 1).
    /// </summary>
    private static int GetMethodId(WorkerResponse loadResponse, string methodName)
    {
        Assert.IsNotNull(loadResponse.MethodDescriptors,
            "Load response must carry MethodDescriptors (item 1 requirement).");
        MethodDescriptorDto? descriptor = System.Linq.Enumerable.FirstOrDefault(
            loadResponse.MethodDescriptors, d => d.Name == methodName);
        Assert.IsNotNull(descriptor, $"No descriptor found for method '{methodName}' in Load response.");
        return descriptor.MethodId;
    }

    [TestMethod]
    public async Task Run_HandlesLoadCallUnloadShutdown_ForRealNativeDll()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("This test requires kernel32.dll, available on Windows only.");
            return;
        }

        Type interfaceType = typeof(IKernel32ProcessId);

        using var input = new LineQueueTextReader();
        using var output = new LineQueueTextWriter();
        Task hostTask = Task.Run(() => EmitWorkerHost.Run(input, output));
        TimeSpan timeout = TimeSpan.FromSeconds(10);

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 1,
            Kind = WorkerRequestKind.Load,
            InterfaceAssemblyPath = interfaceType.Assembly.Location,
            InterfaceTypeFullName = interfaceType.FullName,
            DllPath = "kernel32.dll",
            CallingConvention = CallingConvention.Winapi,
        }));
        WorkerResponse loadResponse = output.TakeResponse(1, timeout);
        Assert.IsTrue(loadResponse.Success, loadResponse.ErrorMessage);
        int handle = loadResponse.Handle;

        // Use the worker-assigned private method ID from the Load response descriptor table
        // (item 1: stable cross-module identity instead of metadata tokens).
        int methodId = GetMethodId(loadResponse, nameof(IKernel32ProcessId.GetCurrentProcessId));

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 2, Kind = WorkerRequestKind.Call, Handle = handle,
            MethodId = methodId, ArgumentsJson = [],
        }));
        WorkerResponse callResponse = output.TakeResponse(2, timeout);
        Assert.IsTrue(callResponse.Success, callResponse.ErrorMessage);
        Assert.AreEqual((uint)Environment.ProcessId, JsonSerializer.Deserialize<uint>(callResponse.ReturnValueJson!));

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest { Id = 3, Kind = WorkerRequestKind.Unload, Handle = handle }));
        WorkerResponse unloadResponse = output.TakeResponse(3, timeout);
        Assert.IsTrue(unloadResponse.Success);

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest { Id = 4, Kind = WorkerRequestKind.Shutdown }));
        WorkerResponse shutdownResponse = output.TakeResponse(4, timeout);
        Assert.IsTrue(shutdownResponse.Success);

        await hostTask.WaitAsync(timeout);
    }

    [TestMethod]
    public async Task Run_RoutesCallsByHandle_WhenTwoInterfacesAreLoadedOnTheSameWorker()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("This test requires kernel32.dll, available on Windows only.");
            return;
        }

        // Exercises the item-32 protocol change (EmitWorkerPool): a single worker holding two
        // independently loaded interfaces must route each Call to the right one by handle, and
        // Unload-ing one must not disturb the other.
        Type processIdType = typeof(IKernel32ProcessId);
        MethodInfo processIdMethod = processIdType.GetMethod(nameof(IKernel32ProcessId.GetCurrentProcessId))!;
        Type tickCountType = typeof(IKernel32TickCount);
        MethodInfo tickCountMethod = tickCountType.GetMethod(nameof(IKernel32TickCount.GetTickCount))!;

        using var input = new LineQueueTextReader();
        using var output = new LineQueueTextWriter();
        Task hostTask = Task.Run(() => EmitWorkerHost.Run(input, output));
        TimeSpan timeout = TimeSpan.FromSeconds(10);

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 1, Kind = WorkerRequestKind.Load,
            InterfaceAssemblyPath = processIdType.Assembly.Location, InterfaceTypeFullName = processIdType.FullName,
            DllPath = "kernel32.dll", CallingConvention = CallingConvention.Winapi,
        }));
        WorkerResponse processIdLoadResponse = output.TakeResponse(1, timeout);
        int processIdHandle = processIdLoadResponse.Handle;
        int processIdMethodId = GetMethodId(processIdLoadResponse, nameof(IKernel32ProcessId.GetCurrentProcessId));

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 2, Kind = WorkerRequestKind.Load,
            InterfaceAssemblyPath = tickCountType.Assembly.Location, InterfaceTypeFullName = tickCountType.FullName,
            DllPath = "kernel32.dll", CallingConvention = CallingConvention.Winapi,
        }));
        WorkerResponse tickCountLoadResponse = output.TakeResponse(2, timeout);
        int tickCountHandle = tickCountLoadResponse.Handle;
        int tickCountMethodId = GetMethodId(tickCountLoadResponse, nameof(IKernel32TickCount.GetTickCount));
        Assert.AreNotEqual(processIdHandle, tickCountHandle);

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 3, Kind = WorkerRequestKind.Call, Handle = processIdHandle,
            MethodId = processIdMethodId, ArgumentsJson = [],
        }));
        WorkerResponse callProcessIdResponse = output.TakeResponse(3, timeout);
        Assert.IsTrue(callProcessIdResponse.Success, callProcessIdResponse.ErrorMessage);
        Assert.AreEqual((uint)Environment.ProcessId, JsonSerializer.Deserialize<uint>(callProcessIdResponse.ReturnValueJson!));

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 4, Kind = WorkerRequestKind.Call, Handle = tickCountHandle,
            MethodId = tickCountMethodId, ArgumentsJson = [],
        }));
        Assert.IsTrue(output.TakeResponse(4, timeout).Success);

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest { Id = 5, Kind = WorkerRequestKind.Unload, Handle = processIdHandle }));
        Assert.IsTrue(output.TakeResponse(5, timeout).Success);

        // Handle for tick count must still work after unloading the unrelated process-id handle.
        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 6, Kind = WorkerRequestKind.Call, Handle = tickCountHandle,
            MethodId = tickCountMethodId, ArgumentsJson = [],
        }));
        Assert.IsTrue(output.TakeResponse(6, timeout).Success);

        // The unloaded handle must be rejected, not silently misrouted to another loaded interface.
        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 7, Kind = WorkerRequestKind.Call, Handle = processIdHandle,
            MethodId = processIdMethodId, ArgumentsJson = [],
        }));
        Assert.IsFalse(output.TakeResponse(7, timeout).Success);

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest { Id = 8, Kind = WorkerRequestKind.Shutdown }));
        Assert.IsTrue(output.TakeResponse(8, timeout).Success);
        await hostTask.WaitAsync(timeout);
    }

    [TestMethod]
    public async Task Run_ExecutesTwoSlowCallsConcurrently_NotSequentially()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("This test requires kernel32.dll, available on Windows only.");
            return;
        }

        // The whole point of item 34: two Call requests dispatched back-to-back, without waiting for
        // the first one's response, must run in parallel on the worker (Task.Run dispatch in
        // EmitWorkerHost.Run) rather than being handled one at a time. Each call sleeps 800ms; if they
        // ran sequentially this test would take >= 1600ms, comfortably distinguishable from the
        // concurrent case (~800ms) even accounting for scheduling jitter.
        Type interfaceType = typeof(IKernel32Sleep);
        MethodInfo method = interfaceType.GetMethod(nameof(IKernel32Sleep.Sleep))!;
        const uint sleepMilliseconds = 800;

        using var input = new LineQueueTextReader();
        using var output = new LineQueueTextWriter();
        Task hostTask = Task.Run(() => EmitWorkerHost.Run(input, output));
        TimeSpan timeout = TimeSpan.FromSeconds(10);

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 1, Kind = WorkerRequestKind.Load,
            InterfaceAssemblyPath = interfaceType.Assembly.Location, InterfaceTypeFullName = interfaceType.FullName,
            DllPath = "kernel32.dll", CallingConvention = CallingConvention.Winapi,
        }));
        WorkerResponse loadResponse = output.TakeResponse(1, timeout);
        Assert.IsTrue(loadResponse.Success, loadResponse.ErrorMessage);
        int handle = loadResponse.Handle;
        int sleepMethodId = GetMethodId(loadResponse, nameof(IKernel32Sleep.Sleep));

        string sleepArgumentJson = JsonSerializer.Serialize(sleepMilliseconds);
        var stopwatch = Stopwatch.StartNew();

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 2, Kind = WorkerRequestKind.Call, Handle = handle,
            MethodId = sleepMethodId, ArgumentsJson = [sleepArgumentJson],
        }));
        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest
        {
            Id = 3, Kind = WorkerRequestKind.Call, Handle = handle,
            MethodId = sleepMethodId, ArgumentsJson = [sleepArgumentJson],
        }));

        WorkerResponse first = output.TakeResponse(2, timeout);
        WorkerResponse second = output.TakeResponse(3, timeout);
        stopwatch.Stop();

        Assert.IsTrue(first.Success, first.ErrorMessage);
        Assert.IsTrue(second.Success, second.ErrorMessage);
        Assert.IsTrue(stopwatch.ElapsedMilliseconds < sleepMilliseconds * 2,
            $"Two {sleepMilliseconds}ms calls took {stopwatch.ElapsedMilliseconds}ms — expected well under " +
            $"{sleepMilliseconds * 2}ms if they ran concurrently instead of one after the other.");

        input.Enqueue(JsonSerializer.Serialize(new WorkerRequest { Id = 4, Kind = WorkerRequestKind.Shutdown }));
        Assert.IsTrue(output.TakeResponse(4, timeout).Success);
        await hostTask.WaitAsync(timeout);
    }

    [TestMethod]
    public void Run_ReportsFailure_WhenNativeDllCannotBeLoaded()
    {
        Type interfaceType = typeof(IKernel32ProcessId);

        var loadRequest = new WorkerRequest
        {
            Id = 1,
            Kind = WorkerRequestKind.Load,
            InterfaceAssemblyPath = interfaceType.Assembly.Location,
            InterfaceTypeFullName = interfaceType.FullName,
            DllPath = "this-native-library-does-not-exist.dll",
            CallingConvention = CallingConvention.Winapi,
        };

        using var input = new StringReader(JsonSerializer.Serialize(loadRequest));
        using var output = new StringWriter();

        EmitWorkerHost.Run(input, output);

        var response = JsonSerializer.Deserialize<WorkerResponse>(output.ToString().Trim())!;
        Assert.IsFalse(response.Success);
        Assert.IsFalse(string.IsNullOrEmpty(response.ErrorMessage));
    }
}
