using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Mono.Cecil;

namespace OpusMutatum;

public static class Globals {
    // OS enum, since Linux and Mac are different
    public enum OS {
        Windows,
        Linux,
        MacOS
    };
    public static OS OperatingSystem = OS.Windows;

    public static string PathToOutput = "modded";
    public static string PathToTemporaryOutput = "modded/temp";

    public static string PathToLightningExe = "Lightning.exe";

    public static string PathToLightning = "Lightning.dll";
    public static string PathToIntermediaryLightning = "IntermediaryLightning.dll";
    public static string PathToModdedLightning = "ModdedLightning.dll";
    public static string PathToNamedLightning = "NamedLightning.dll";

    public static MutatumTasks Tasks = null;
    public static List<System.Threading.Tasks.Task> ConcurrentTasks = [];

    private static readonly Dictionary<string, Assembly> CachedAssemblies = new();
    private static readonly Dictionary<string, AssemblyDefinition> CachedAssemblyDefs = new();

    private static Lock Lock = new();

    public static bool TryLoadAssembly(string path, out Assembly assembly) {
        assembly = null;
        string filename = Path.GetFileName(path);

        if (CachedAssemblies.TryGetValue(path, out assembly)) {
            Console.WriteLine($"Loaded {filename} from cache.");
            return true;
        }

        if (!File.Exists(path)) {
            Console.WriteLine($"{filename} not found!");
            return false;
        }

        Console.WriteLine($"Reading {filename}...");
        try {
            CachedAssemblies[path] = assembly = Assembly.LoadFrom(path);
        } catch (Exception e) {
            Console.WriteLine($"Failed to load {filename}: {e.Message}");
            return false;
        }

        Console.WriteLine($"Found {filename}: {assembly!.FullName}");
        return true;
    }

    public static bool TryLoadAssemblyDef(string path, out AssemblyDefinition assemblyDef, bool logConsoleNormal = true) {
        assemblyDef = null;
        string filename = Path.GetFileName(path);

        lock (Lock) {

            if (CachedAssemblyDefs.TryGetValue(path, out assemblyDef)) {
                if (logConsoleNormal) Console.WriteLine($"Loaded {filename} from cache.");
                return true;
            }

            if (!File.Exists(path)) {
                Console.WriteLine($"{filename} not found!");
                return false;
            }

            if (logConsoleNormal) Console.WriteLine($"Reading {filename}...");
            try {
                CachedAssemblyDefs[path] = assemblyDef = AssemblyDefinition.ReadAssembly(path)
                    ?? throw new Exception("Failed to read assembly definition.");
            } catch (Exception e) {
                Console.WriteLine($"Failed to load {filename}: {e.Message}");
                return false;
            }

            if (logConsoleNormal) Console.WriteLine($"Found {filename}: {assemblyDef!.FullName}");
            return true;
        }
    }

    public static bool TryLoadLightningExe(out AssemblyDefinition lightningExeAssemblyDef)
        => TryLoadAssemblyDef(PathToLightningExe, out lightningExeAssemblyDef);

    public static bool TryLoadLightning(out AssemblyDefinition lightningAssemblyDef, bool logConsoleNormal = true)
        => TryLoadAssemblyDef(Path.Combine(PathToOutput, PathToLightning), out lightningAssemblyDef, logConsoleNormal);
    public static bool TryLoadIntermediaryLightning(out AssemblyDefinition intermediaryLightningAssemblyDef, bool logConsoleNormal = true)
        => TryLoadAssemblyDef(Path.Combine(PathToOutput, PathToIntermediaryLightning), out intermediaryLightningAssemblyDef, logConsoleNormal);
    public static bool TryLoadModdedLightning(out AssemblyDefinition moddedLightningAssemblyDef)
        => TryLoadAssemblyDef(Path.Combine(PathToOutput, PathToModdedLightning), out moddedLightningAssemblyDef);

    public static void RunAndWait(string command, RunDebugger debugger = null, bool throwOnInternalError = false) {

        Console.WriteLine($"Running `{command}`...");

        ProcessStartInfo startInfo = OperatingSystem switch {
            OS.Windows => new ProcessStartInfo {
                WindowStyle = ProcessWindowStyle.Hidden,
                FileName = "cmd.exe",
                Arguments = $"/C \"{command}\""
            },
            OS.Linux => new ProcessStartInfo {
                FileName = "bash",
                Arguments = $"-c \"{command}\""
            },
            OS.MacOS => new ProcessStartInfo {
                FileName = "bash",
                Arguments = $"-c \"{command}\""
            },
            _ => new ProcessStartInfo()
        };
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.UseShellExecute = false;

        switch (Globals.OperatingSystem) {
            case Globals.OS.Windows:
                if (startInfo.EnvironmentVariables.ContainsKey("Path"))
                    startInfo.EnvironmentVariables["Path"] = startInfo.EnvironmentVariables["Path"] + ";" + Directory.GetCurrentDirectory();
                break;
            case Globals.OS.MacOS:
            case Globals.OS.Linux:
                if (startInfo.EnvironmentVariables.ContainsKey("PATH"))
                    startInfo.EnvironmentVariables["PATH"] = startInfo.EnvironmentVariables["PATH"] + ":" + Directory.GetCurrentDirectory();
                break;
        }

        Process process = new() { StartInfo = startInfo };
        debugger?.BeforeProcessStart();
        // TODO: could mirror log output to file, etc, if we want?
        process.OutputDataReceived += (sender, args) => Console.WriteLine(args.Data);
        process.ErrorDataReceived += (sender, args) => Console.Error.WriteLine(args.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        debugger?.HandleRunningProcess(process);
        process.WaitForExit();

        Console.WriteLine($"Process exited with code {process.ExitCode}.");
        if (throwOnInternalError && process.ExitCode != 0) throw new InternalProcessError($"Failed to run command '{command}'");
    }
    public static void RunAndWaitDotnet(string argsString, RunDebugger debugger = null, bool throwOnInternalError = false) {

        if (Environment.GetEnvironmentVariables() != null && Environment.GetEnvironmentVariables().Contains("Path")) {
            var exePathCandidates = Environment.GetEnvironmentVariable("Path").Split(";").Where(path => path.EndsWith("dotnet\\") || path.EndsWith("dotnet/") || path.EndsWith("dotnet")).ToList();
            if (exePathCandidates.Count() == 0) {
                throw new InternalProcessError("Your PATH does not contain any dotnet executable");
            }

            if (exePathCandidates.Count() >= 2) {
                Console.WriteLine($"You have multiple 'dotnet' executables on your PATH ({exePathCandidates.Count()} found)");
                // If there are two paths, one of which in "Program Files" and one in "Program Files (x86)", remove the (x86) one arbitrarily.
                Func<String, bool> isX86Specific = path => path.Contains("\\Program Files (x86)\\");
                if (exePathCandidates.Any(isX86Specific) && !exePathCandidates.All(isX86Specific)) {
                    Console.WriteLine($"Skipping {exePathCandidates.Where(isX86Specific).Count()} 'dotnet' paths in 'Program Files (x86)' (usually the other one will work)");
                    exePathCandidates = exePathCandidates.Where(path => !isX86Specific(path)).ToList();
                }
            }

            if (exePathCandidates.Count() >= 2) {
                throw new InternalProcessError($"Your PATH contains multiple dotnet executables: {string.Join(", ", exePathCandidates.Select(path => $"\"{path}\""))}");
            }

            var exePath = exePathCandidates[0];
            exePath = Directory.EnumerateDirectories(exePath).SingleOrDefault(path => path.EndsWith("x64"), exePath);
            exePath = Directory.EnumerateFiles(exePath).Single(path => Path.GetFileName(path) == "dotnet.exe");

            var command = "\"" + exePath + "\" " + argsString;
            RunAndWait(command, debugger, throwOnInternalError);
        } else
            RunAndWait($"dotnet {argsString}", debugger, throwOnInternalError);
    }

    public class InternalProcessError : Exception {
        public InternalProcessError(string message) : base(message) { }
        public InternalProcessError(string message, Exception innerException) : base(message, innerException) { }
    }
}
