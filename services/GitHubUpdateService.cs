using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DadPlanner2.Services;

public sealed class GitHubUpdateService
{
    private const string ReleasesUrl = "https://api.github.com/repos/ArchKaine/DadPlanner2/releases/latest";
    private readonly HttpClient _httpClient;

    public GitHubUpdateService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("DadPlanner2-Updater/1.0");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public async Task<UpdateResult> CheckAndUpdateAsync(int processId)
    {
        string? sourceRoot = FindSourceRoot(AppContext.BaseDirectory);
        if (sourceRoot != null)
            return await UpdateSourceCheckoutAsync(sourceRoot, processId);

        using var response = await _httpClient.GetAsync(ReleasesUrl);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return new UpdateResult(false, "No GitHub release has been published yet.");
        response.EnsureSuccessStatusCode();
        using var release = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        string tag = release.RootElement.GetProperty("tag_name").GetString()
                     ?? throw new InvalidDataException("The latest release has no tag name.");
        Version latestVersion = ParseVersion(tag);
        Version assemblyVersion = typeof(GitHubUpdateService).Assembly.GetName().Version ?? new Version(1, 0);
        Version currentVersion = new(
            assemblyVersion.Major,
            Math.Max(assemblyVersion.Minor, 0),
            Math.Max(assemblyVersion.Build, 0));
        if (!IsNewerVersion(tag, currentVersion))
            return new UpdateResult(false, $"DadPlanner2 {latestVersion} is already up to date.");

        string rid = GetRuntimeIdentifier();
        string assetName = $"DadPlanner2-{rid}.zip";
        JsonElement assets = release.RootElement.GetProperty("assets");
        JsonElement asset = assets.EnumerateArray()
            .FirstOrDefault(candidate => candidate.GetProperty("name").GetString() == assetName);
        if (asset.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException($"Release {tag} does not include the {rid} update package.");

        string digest = asset.GetProperty("digest").GetString() ?? "";
        string expectedHash = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? digest["sha256:".Length..]
            : "";
        if (!Regex.IsMatch(expectedHash, "^[0-9a-fA-F]{64}$"))
            throw new InvalidDataException($"Release asset {assetName} does not have a valid SHA-256 digest.");

        string downloadUrl = asset.GetProperty("browser_download_url").GetString()
                             ?? throw new InvalidDataException($"Release asset {assetName} has no download URL.");
        string executablePath = Environment.ProcessPath
                                ?? throw new InvalidOperationException("Could not locate the running application.");
        string installDirectory = Path.GetDirectoryName(Path.GetFullPath(executablePath))
                                  ?? throw new InvalidOperationException("Could not locate the application directory.");
        string parentDirectory = Directory.GetParent(installDirectory)?.FullName
                                 ?? throw new InvalidOperationException("The application directory cannot be replaced.");
        string token = Guid.NewGuid().ToString("N");
        string archivePath = Path.Combine(Path.GetTempPath(), $"dadplanner-update-{token}.zip");
        string stagingDirectory = Path.Combine(parentDirectory, $".dadplanner-update-{token}");
        string backupDirectory = Path.Combine(parentDirectory, $".dadplanner-backup-{token}");

        try
        {
            using (var downloadResponse = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                downloadResponse.EnsureSuccessStatusCode();
                await using var downloadStream = await downloadResponse.Content.ReadAsStreamAsync();
                await using var archiveStream = File.Create(archivePath);
                await downloadStream.CopyToAsync(archiveStream);
            }

            using (var archiveStream = File.OpenRead(archivePath))
            {
                string actualHash = Convert.ToHexString(SHA256.HashData(archiveStream));
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The downloaded {assetName} failed SHA-256 verification.");
            }

            Directory.CreateDirectory(stagingDirectory);
            ZipFile.ExtractToDirectory(archivePath, stagingDirectory);
            string executableName = Path.GetFileName(executablePath);
            string stagedExecutable = Path.Combine(stagingDirectory, executableName);
            if (!File.Exists(stagedExecutable))
                throw new InvalidDataException($"The update package is missing {executableName}.");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(
                    stagedExecutable,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

            StartBinaryUpdateHelper(processId, stagingDirectory, installDirectory, backupDirectory, executableName);
            return new UpdateResult(true, $"Installing DadPlanner2 {latestVersion}. The app will restart when the update is complete.");
        }
        catch
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, true);
            throw;
        }
        finally
        {
            if (File.Exists(archivePath))
                File.Delete(archivePath);
        }
    }

    private static async Task<UpdateResult> UpdateSourceCheckoutAsync(string root, int processId)
    {
        string status = await RunProcessAsync(
            "git",
            root,
            "status --porcelain --untracked-files=normal -- . :(glob,exclude)**/bin/** :(glob,exclude)**/obj/**");
        if (!string.IsNullOrWhiteSpace(status))
            throw new InvalidOperationException("The source checkout has local changes. Commit, stash, or remove them before updating.");

        string stagedBuildChanges = await RunProcessAsync("git", root, "diff --cached --name-only -- bin obj");
        if (!string.IsNullOrWhiteSpace(stagedBuildChanges))
            throw new InvalidOperationException("Generated build files are staged. Unstage them before updating the source checkout.");

        string branch = await RunProcessAsync("git", root, "branch --show-current");
        if (!string.Equals(branch.Trim(), "main", StringComparison.Ordinal))
            throw new InvalidOperationException($"Source updates are supported only on the main branch (currently on '{branch.Trim()}').");

        await RunProcessAsync("git", root, "fetch --quiet origin main");
        string counts = await RunProcessAsync("git", root, "rev-list --left-right --count HEAD...origin/main");
        string[] values = counts.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 2 ||
            !int.TryParse(values[0], out int localCommits) ||
            !int.TryParse(values[1], out int remoteCommits))
            throw new InvalidDataException("Could not determine whether the source checkout is behind origin/main.");

        if (remoteCommits == 0)
        {
            if (localCommits > 0)
                throw new InvalidOperationException("The source checkout is ahead of or has diverged from origin/main; it was not changed.");
            return new UpdateResult(false, "The source checkout is already up to date.");
        }
        if (localCommits > 0)
            throw new InvalidOperationException("The source checkout has diverged from origin/main; it was not changed.");

        await RunProcessAsync("git", root, "restore --worktree -- bin obj");
        await RunProcessAsync("git", root, "merge --ff-only origin/main");
        StartSourceRestartHelper(processId, root);
        return new UpdateResult(true, "Source updated from origin/main. DadPlanner2 will restart from the updated checkout.");
    }

    private static async Task<string> RunProcessAsync(string fileName, string workingDirectory, string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                WorkingDirectory = workingDirectory,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        process.Start();
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string output = await outputTask;
        string error = await errorTask;
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? output : error.Trim());
        return output.Trim();
    }

    private static string? FindSourceRoot(string startDirectory)
    {
        DirectoryInfo? directory = new DirectoryInfo(startDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DadPlanner2.csproj")) &&
                (Directory.Exists(Path.Combine(directory.FullName, ".git")) ||
                 File.Exists(Path.Combine(directory.FullName, ".git"))))
                return directory.FullName;
            directory = directory.Parent;
        }
        return null;
    }

    internal static bool IsNewerVersion(string tag, Version currentVersion) =>
        ParseVersion(tag) > currentVersion;

    private static Version ParseVersion(string tag)
    {
        Match match = Regex.Match(tag, @"^v?(\d+)\.(\d+)\.(\d+)");
        if (!match.Success || !Version.TryParse(match.Groups[1].Value + "." + match.Groups[2].Value + "." + match.Groups[3].Value, out var version))
            throw new InvalidDataException($"Release tag '{tag}' is not a supported semantic version.");
        return version;
    }

    private static string GetRuntimeIdentifier()
    {
        string os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "win" :
            RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "osx" :
            RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "linux" :
            throw new PlatformNotSupportedException("Automatic updates are not supported on this operating system.");
        string architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => throw new PlatformNotSupportedException("Automatic updates are not supported for this processor architecture.")
        };
        return $"{os}-{architecture}";
    }

    private static void StartBinaryUpdateHelper(int processId, string stagingDirectory, string installDirectory, string backupDirectory, string executableName)
    {
        string scriptPath = Path.Combine(Path.GetTempPath(), $"dadplanner-install-{Guid.NewGuid():N}{(OperatingSystem.IsWindows() ? ".ps1" : ".sh")}");
        string content = OperatingSystem.IsWindows()
            ? $"$ErrorActionPreference = 'Stop'\nWait-Process -Id {processId}\n$stage = {PowerShellLiteral(stagingDirectory)}\n$target = {PowerShellLiteral(installDirectory)}\n$backup = {PowerShellLiteral(backupDirectory)}\n$app = Join-Path $target {PowerShellLiteral(executableName)}\nMove-Item -LiteralPath $target -Destination $backup\ntry {{ Move-Item -LiteralPath $stage -Destination $target }} catch {{ Move-Item -LiteralPath $backup -Destination $target; throw }}\nStart-Process -FilePath $app -WorkingDirectory $target\nRemove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue\n"
            : $"#!/bin/sh\npid={processId}\nstage={ShellLiteral(stagingDirectory)}\ntarget={ShellLiteral(installDirectory)}\nbackup={ShellLiteral(backupDirectory)}\napp={ShellLiteral(executableName)}\nwhile kill -0 \"$pid\" 2>/dev/null; do sleep 1; done\nmv \"$target\" \"$backup\" || exit 1\nif mv \"$stage\" \"$target\"; then rm -rf \"$backup\"; (cd \"$target\" && \"./$app\" >/dev/null 2>&1 &) ; else mv \"$backup\" \"$target\"; exit 1; fi\n";
        File.WriteAllText(scriptPath, content);

        ProcessStartInfo startInfo;
        if (OperatingSystem.IsWindows())
        {
            startInfo = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Directory.GetParent(installDirectory)?.FullName ?? Path.GetTempPath()
            };
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);
        }
        else
        {
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            startInfo = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(scriptPath);
        }

        if (Process.Start(startInfo) is null)
            throw new InvalidOperationException("Could not start the update installer.");
    }

    private static void StartSourceRestartHelper(int processId, string sourceRoot)
    {
        string scriptPath = Path.Combine(Path.GetTempPath(), $"dadplanner-restart-{Guid.NewGuid():N}{(OperatingSystem.IsWindows() ? ".ps1" : ".sh")}");
        string projectPath = Path.Combine(sourceRoot, "DadPlanner2.csproj");
        string content = OperatingSystem.IsWindows()
            ? $"Wait-Process -Id {processId}\nStart-Process -FilePath 'dotnet' -ArgumentList @('run', '--project', {PowerShellLiteral(projectPath)}, '--no-restore') -WorkingDirectory {PowerShellLiteral(sourceRoot)}\n"
            : $"#!/bin/sh\nwhile kill -0 {processId} 2>/dev/null; do sleep 1; done\ncd {ShellLiteral(sourceRoot)} || exit 1\nexec dotnet run --project {ShellLiteral(projectPath)} --no-restore\n";
        File.WriteAllText(scriptPath, content);

        ProcessStartInfo startInfo;
        if (OperatingSystem.IsWindows())
        {
            startInfo = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);
        }
        else
        {
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            startInfo = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(scriptPath);
        }
        if (Process.Start(startInfo) is null)
            throw new InvalidOperationException("Could not restart the updated source checkout.");
    }

    private static string PowerShellLiteral(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string ShellLiteral(string value) => "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
}

public sealed record UpdateResult(bool RestartRequired, string Message);
