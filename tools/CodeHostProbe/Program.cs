using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GaiaDesktop.CodeHostProbe;

// Standalone Windows acceptance harness only. No persistent service, installation or third-party clients.
internal static class Program
{
    private const byte Version = 1;
    private const byte Status = 1;
    private const byte DiscoverRepository = 2;
    private const byte Denied = 0;
    private const byte Ready = 1;
    private const byte Calendar = 2;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint id);

    public static async Task Main(string[] args)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        if (args.Length == 3)
        {
            await RunClientAsync(args[0], uint.Parse(args[1], CultureInfo.InvariantCulture), args[2], token);
            return;
        }

        var name = $"gaia-code-probe-{Guid.NewGuid():N}";
        await using var first = OpenPipe(name, PipeOptions.FirstPipeInstance);
        await using var second = OpenPipe(name);
        await using var third = OpenPipe(name);
        var metadata = ReadGrantedMetadata();
        using var assistant = StartClient(name, "assistant");
        using var code = StartClient(name, "code");
        using var other = StartClient(name, "unregistered");
        var exited = assistant.WaitForExitAsync(token);

        await Task.WhenAll(new[] { first, second, third }
            .Select(pipe => HandleAsync(pipe, code, assistant, metadata, exited, token)));
        foreach (var child in new[] { code, assistant, other })
        {
            await child.WaitForExitAsync(token);
            if (child.ExitCode != 0)
                throw new InvalidOperationException("Peer verification failed.");
        }

        Console.WriteLine("PASS two registered clients, unregistered peer denied, unknown version/method and wrong grant denied, Code survived Assistant exit.");
    }

    private static async Task HandleAsync(NamedPipeServerStream server, Process code, Process assistant,
        byte metadata, Task exited, CancellationToken token)
    {
        await server.WaitForConnectionAsync(token);
        var request = new byte[3];
        while (await server.ReadAsync(request.AsMemory(0, 1), token) == 1)
        {
            await server.ReadExactlyAsync(request.AsMemory(1), token);
            if (!GetNamedPipeClientProcessId(server.SafePipeHandle, out var pid))
                throw new InvalidOperationException("Unable to authenticate client.");

            var isCode = pid == code.Id && !code.HasExited;
            var isAssistant = pid == assistant.Id && !assistant.HasExited;
            var answer = request switch
            {
                [Version, Status, 0] when isCode || isAssistant => Ready,
                [Version, DiscoverRepository, 1] when isCode => metadata,
                _ => Denied
            };
            await server.WriteAsync(new[] { answer }, token);
            if (isCode && request is [Version, DiscoverRepository, 1])
            {
                await exited;
                await server.WriteAsync(new[] { Ready }, token);
            }
        }
    }

    private static byte ReadGrantedMetadata()
    {
        // Only the operator-created fixture under the build directory. Never take a path from IPC.
        var root = Path.Combine(AppContext.BaseDirectory, "calendar");
        var git = Path.Combine(root, ".git");
        var head = Path.Combine(git, "HEAD");
        foreach (var path in new[] { root, git, head })
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Expected direct fixture paths.");
        }

        if (new FileInfo(head).Length > 128 || File.ReadAllText(head).Trim() != "ref: refs/heads/develop")
            throw new InvalidOperationException("Create the empty Calendar fixture on develop first.");

        return Calendar;
    }

    private static NamedPipeServerStream OpenPipe(string pipe, PipeOptions extra = PipeOptions.None)
        => new(pipe, PipeDirection.InOut, 3, PipeTransmissionMode.Byte,
            PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous | extra);

    private static Process StartClient(string pipe, string role)
        => Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { pipe, Environment.ProcessId.ToString(CultureInfo.InvariantCulture), role }
        }) ?? throw new InvalidOperationException("Could not start peer.");

    private static async Task RunClientAsync(string name, uint serverPid, string test, CancellationToken token)
    {
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, System.Security.Principal.TokenImpersonationLevel.Identification);
        await client.ConnectAsync(token);
        if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out var pid) || pid != serverPid)
            throw new InvalidOperationException("Unexpected helper identity.");

        async Task ExpectAsync(byte expected)
        {
            var response = new byte[1];
            await client.ReadExactlyAsync(response, token);
            if (response[0] != expected)
                throw new InvalidOperationException("Unexpected authorization response.");
        }

        async Task SendAsync(byte version, byte operation, byte grant, byte expected)
        {
            await client.WriteAsync(new byte[] { version, operation, grant }, token);
            await ExpectAsync(expected);
        }

        await SendAsync(Version, Status, 0, test == "unregistered" ? Denied : Ready);
        await SendAsync(Version + 1, Status, 0, Denied);
        await SendAsync(Version, 255, 0, Denied);
        await SendAsync(Version, DiscoverRepository, 2, Denied);
        await SendAsync(Version, DiscoverRepository, 1, test == "code" ? Calendar : Denied);
        if (test == "code")
        {
            await ExpectAsync(Ready);
            await SendAsync(Version, Status, 0, Ready);
        }
    }
}
