using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ADBFileTransfer
{
    public class AdbDevice
    {
        public string Serial { get; set; }
        public string State { get; set; }
        public string Model { get; set; }

        public override string ToString()
        {
            if (!string.IsNullOrEmpty(Model))
                return string.Format("{0} ({1}) [{2}]", Model, Serial, State);
            return string.Format("{0} [{1}]", Serial, State);
        }
    }

    public class RemoteEntry
    {
        public string Name { get; set; }
        public string FullPath { get; set; }
        public bool IsDirectory { get; set; }
        public bool IsSymlink { get; set; }
        public long Size { get; set; }
        public string Modified { get; set; }
        public string Permissions { get; set; }
    }

    public class AdbResult
    {
        public int ExitCode { get; set; }
        public string StdOut { get; set; }
        public string StdErr { get; set; }
    }

    public class AdbClient
    {
        public string AdbPath { get; set; }

        public AdbClient()
        {
            AdbPath = ResolveAdbPath();
        }

        public static string ResolveAdbPath()
        {
            string localAdb = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "adb.exe");
            if (File.Exists(localAdb)) return localAdb;

            string extracted = EnsureEmbeddedPlatformTools();
            if (!string.IsNullOrEmpty(extracted) && File.Exists(extracted)) return extracted;

            string platformTools = @"C:\platform-tools\adb.exe";
            if (File.Exists(platformTools)) return platformTools;

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = pathEnv.Split(';');
            foreach (string dir in parts)
            {
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    string candidate = Path.Combine(dir.Trim(), "adb.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
            return "adb.exe";
        }

        private static string EnsureEmbeddedPlatformTools()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                if (asm.GetManifestResourceInfo("adb.exe") == null) return null;

                string targetDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"ZestADB\platform-tools"
                );
                Directory.CreateDirectory(targetDir);

                string[] files = new[] { "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll" };
                foreach (string name in files)
                {
                    string dest = Path.Combine(targetDir, name);
                    using (Stream res = asm.GetManifestResourceStream(name))
                    {
                        if (res == null) continue;
                        if (!File.Exists(dest) || new FileInfo(dest).Length != res.Length)
                        {
                            using (FileStream fs = File.Create(dest))
                            {
                                res.CopyTo(fs);
                            }
                        }
                    }
                }
                return Path.Combine(targetDir, "adb.exe");
            }
            catch
            {
                return null;
            }
        }

        public Task<AdbResult> RunAsync(string arguments, Action<string> onOutput, CancellationToken token)
        {
            return Task.Run(delegate
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = AdbPath;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                StringBuilder outSb = new StringBuilder();
                StringBuilder errSb = new StringBuilder();

                using (Process proc = new Process())
                {
                    proc.StartInfo = psi;
                    proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            outSb.AppendLine(e.Data);
                            if (onOutput != null) onOutput(e.Data);
                        }
                    };
                    proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            errSb.AppendLine(e.Data);
                            if (onOutput != null) onOutput(e.Data);
                        }
                    };

                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    while (!proc.WaitForExit(100))
                    {
                        if (token.IsCancellationRequested)
                        {
                            try { proc.Kill(); } catch { }
                            token.ThrowIfCancellationRequested();
                        }
                    }

                    proc.WaitForExit();
                    return new AdbResult
                    {
                        ExitCode = proc.ExitCode,
                        StdOut = outSb.ToString(),
                        StdErr = errSb.ToString()
                    };
                }
            }, token);
        }

        public async Task<List<AdbDevice>> GetDevicesAsync(CancellationToken token)
        {
            List<AdbDevice> list = new List<AdbDevice>();
            AdbResult res = await RunAsync("devices -l", null, token);
            string[] lines = res.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.StartsWith("List of devices") || line.StartsWith("*")) continue;
                string[] parts = Regex.Split(line, @"\s+");
                if (parts.Length < 2) continue;

                AdbDevice dev = new AdbDevice();
                dev.Serial = parts[0];
                dev.State = parts[1];
                for (int i = 2; i < parts.Length; i++)
                {
                    if (parts[i].StartsWith("model:"))
                        dev.Model = parts[i].Substring(6).Replace('_', ' ');
                }
                list.Add(dev);
            }
            return list;
        }

        public async Task<List<RemoteEntry>> ListDirectoryAsync(string serial, string remotePath, CancellationToken token)
        {
            List<RemoteEntry> entries = new List<RemoteEntry>();
            string escaped = QuoteShellArg(remotePath.EndsWith("/") ? remotePath : remotePath + "/");
            string args = string.Format("-s \"{0}\" shell \"ls -la {1}\"", serial, escaped);
            AdbResult res = await RunAsync(args, null, token);

            string[] lines = res.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Regex rx = new Regex(@"^([\-dlbcsp][rwxstST\-]{9})\s+\d+\s+\S+\s+\S+\s+(\d+)?\s*(\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2})\s+(.+)$");

            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.StartsWith("total ")) continue;

                Match m = rx.Match(line);
                if (!m.Success) continue;

                string perms = m.Groups[1].Value;
                long size = 0;
                if (m.Groups[2].Success) long.TryParse(m.Groups[2].Value, out size);
                string date = m.Groups[3].Value;
                string namePart = m.Groups[4].Value.Trim();

                bool isSymlink = perms.StartsWith("l");
                bool isDir = perms.StartsWith("d");

                if (isSymlink && namePart.Contains(" -> "))
                {
                    int idx = namePart.IndexOf(" -> ", StringComparison.Ordinal);
                    namePart = namePart.Substring(0, idx);
                    isDir = true;
                }

                if (namePart == "." || namePart == "..") continue;

                string cleanParent = remotePath == "/" ? "" : remotePath.TrimEnd('/');
                RemoteEntry entry = new RemoteEntry();
                entry.Name = namePart;
                entry.FullPath = cleanParent + "/" + namePart;
                entry.IsDirectory = isDir;
                entry.IsSymlink = isSymlink;
                entry.Size = size;
                entry.Modified = date;
                entry.Permissions = perms;
                entries.Add(entry);
            }

            entries.Sort(delegate(RemoteEntry a, RemoteEntry b)
            {
                if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            return entries;
        }

        public Task<AdbResult> PushAsync(string serial, string localPath, string remoteDir, Action<string> onOutput, CancellationToken token)
        {
            string args = string.Format("-s \"{0}\" push \"{1}\" \"{2}\"", serial, localPath, remoteDir);
            return RunAsync(args, onOutput, token);
        }

        public Task<AdbResult> PullAsync(string serial, string remotePath, string localDest, Action<string> onOutput, CancellationToken token)
        {
            string args = string.Format("-s \"{0}\" pull \"{1}\" \"{2}\"", serial, remotePath, localDest);
            return RunAsync(args, onOutput, token);
        }

        public async Task<AdbResult> TurboPullFolderAsync(string serial, string remoteFolderPath, string localDestDir, Action<string> onOutput, CancellationToken token)
        {
            string cleanRemote = remoteFolderPath.TrimEnd('/');
            int lastSlash = cleanRemote.LastIndexOf('/');
            string parentDir = lastSlash <= 0 ? "/" : cleanRemote.Substring(0, lastSlash);
            string folderName = lastSlash < 0 ? cleanRemote : cleanRemote.Substring(lastSlash + 1);
            string tempTarRemote = "/sdcard/.adb_turbo_transfer.tar";
            string tempTarLocal = Path.Combine(localDestDir, folderName + ".tar");

            if (onOutput != null) onOutput("Turbo Tar: packing " + cleanRemote + " on device...");
            string tarArgs = string.Format("-s \"{0}\" shell \"tar -cf {1} -C {2} {3}\"",
                serial, tempTarRemote, QuoteShellArg(parentDir), QuoteShellArg(folderName));
            AdbResult tarRes = await RunAsync(tarArgs, onOutput, token);
            if (tarRes.ExitCode != 0) return tarRes;

            if (onOutput != null) onOutput("Turbo Tar: pulling archive to " + tempTarLocal + "...");
            AdbResult pullRes = await PullAsync(serial, tempTarRemote, tempTarLocal, onOutput, token);

            await RunAsync(string.Format("-s \"{0}\" shell \"rm -f {1}\"", serial, tempTarRemote), null, CancellationToken.None);
            return pullRes;
        }

        public Task<AdbResult> CreateDirectoryAsync(string serial, string remotePath, CancellationToken token)
        {
            string args = string.Format("-s \"{0}\" shell \"mkdir -p {1}\"", serial, QuoteShellArg(remotePath));
            return RunAsync(args, null, token);
        }

        public Task<AdbResult> DeleteAsync(string serial, string remotePath, CancellationToken token)
        {
            string args = string.Format("-s \"{0}\" shell \"rm -rf {1}\"", serial, QuoteShellArg(remotePath));
            return RunAsync(args, null, token);
        }

        public async Task<long> GetRemoteSizeBytesAsync(string serial, string remotePath, CancellationToken token)
        {
            string q = QuoteShellArg(remotePath);
            string args = string.Format("-s \"{0}\" shell \"if [ -d {1} ]; then du -sk {1} 2>/dev/null; else stat -c %s {1} 2>/dev/null; fi\"", serial, q);
            AdbResult res = await RunAsync(args, null, token);
            string txt = (res.StdOut ?? "").Trim();
            if (string.IsNullOrEmpty(txt)) return 0;

            string first = txt.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
            long val = 0;
            if (!long.TryParse(first, out val)) return 0;
            if (txt.Contains("\t") || txt.Contains(" ")) return val * 1024L;
            return val;
        }

        public Task<AdbResult> RenameAsync(string serial, string oldRemotePath, string newRemotePath, CancellationToken token)
        {
            string args = string.Format("-s \"{0}\" shell \"mv {1} {2}\"", serial, QuoteShellArg(oldRemotePath), QuoteShellArg(newRemotePath));
            return RunAsync(args, null, token);
        }

        public Task<AdbResult> InstallApkAsync(string serial, string localApkPath, Action<string> onOutput, CancellationToken token)
        {
            string args = string.Format("-s \"{0}\" install -r \"{1}\"", serial, localApkPath);
            return RunAsync(args, onOutput, token);
        }

        public async Task<string> GetStorageSummaryAsync(string serial, CancellationToken token)
        {
            string args = string.Format("-s \"{0}\" shell \"df -h /sdcard 2>/dev/null | tail -n 1\"", serial);
            AdbResult res = await RunAsync(args, null, token);
            string line = (res.StdOut ?? "").Trim();
            string[] parts = Regex.Split(line, @"\s+");
            if (parts.Length >= 5)
            {
                return string.Format("Storage: {0} free / {1} ({2})", parts[3], parts[1], parts[4]);
            }
            return "";
        }

        public Task<AdbResult> ConnectWirelessAsync(string hostPort, CancellationToken token)
        {
            string args = string.Format("connect \"{0}\"", hostPort.Trim());
            return RunAsync(args, null, token);
        }

        private static string QuoteShellArg(string arg)
        {
            return "'" + arg.Replace("'", "'\\''") + "'";
        }
    }
}
