using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Adb;

public interface IProcessRunner
{
    /// <summary>Runs a tool without a window and returns its standard output.</summary>
    Task<string> RunAsync(string fileName, string arguments, CancellationToken cancellationToken);

    /// <summary>
    /// Starts a program that keeps running, even after Visual Studio closes. Ends with its exit code.
    /// </summary>
    Task<int> RunProgramAsync(string fileName, string arguments, Action<string> onOutputLine);
}

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<string> RunAsync(string fileName, string arguments, CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            },
            EnableRaisingEvents = true,
        };
        var exited = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new System.Text.StringBuilder();

        // The daemon started by "adb start-server" can inherit the output pipe and keep it open,
        // so completion follows the process exit, not the end of the stream.
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (output)
                {
                    output.AppendLine(e.Data);
                }
            }
        };
        process.Exited += (_, _) => exited.TrySetResult(string.Empty);

        process.Start();
        process.BeginOutputReadLine();
        using (cancellationToken.Register(() =>
        {
            exited.TrySetCanceled(cancellationToken);
            try
            {
                process.Kill();
            }
            catch (System.Exception e) when (e is System.InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Already exited.
            }
        }))
        {
            await exited.Task.ConfigureAwait(false);
        }

        await Task.Delay(100, cancellationToken).ConfigureAwait(false); // lets the last lines arrive
        lock (output)
        {
            return output.ToString();
        }
    }

    public async Task<int> RunProgramAsync(string fileName, string arguments, Action<string> onOutputLine)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
            EnableRaisingEvents = true,
        };
        var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLine(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is not null)
            {
                onOutputLine(e.Data);
            }
        }

        process.OutputDataReceived += OnLine;
        process.ErrorDataReceived += OnLine;
        process.Exited += (_, _) => exited.TrySetResult(process.ExitCode);

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var code = await exited.Task.ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false); // lets the last lines arrive
        return code;
    }
}
