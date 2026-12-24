using System;
using System.Collections.Generic;
using System.IO;

namespace OpusMutatum;

public static class TaskParser {

    public static string TasksPath = "tasks.txt";
    static readonly string exampleFileData = "Tasks:\r\n* strings --onlyOnChange\r\n* intermediary --onlyOnChange\r\n* merge --onlyOnChange --asNamed\r\n* run --readLogs\r\n\r\nAutoExit:\r\n  true";

    private static string tasksCloneTargetPath = "";
    public static MutatumTasks ReadTasksFromFile() {

        string tasksFilePath = Path.Combine(Directory.GetCurrentDirectory(), TasksPath);
        if (!File.Exists(tasksFilePath)) {
            Console.WriteLine("Didn't find config file at: " + tasksFilePath);
            Console.WriteLine("Generating default file.");
            using var file = File.CreateText(tasksFilePath);
            file.WriteLine(exampleFileData);
        }
        var tasks = FromFile(tasksFilePath);
        if (tasksCloneTargetPath != "") CloneTasksTxt(tasksCloneTargetPath);
        return tasks;
    }

    private static MutatumTasks FromFile(string filePath) {
        string tasksFolder = Path.GetDirectoryName(filePath);
        MutatumTasks toReturn = new(tasksFolder);

        using (StreamReader st = new(filePath)) {
            string line;
            ReadingMode readingMode = ReadingMode.None;
            bool isList = false;

            while ((line = st.ReadLine()) != null) {
                if (line == "") continue;
                line = line.Trim([' ']);
                if (line.StartsWith('#')) { continue; }

                if (line.StartsWith('*') && readingMode != ReadingMode.None) {
                    line = line[1..].Trim([' ']);
                    isList = true;
                } else if (isList) readingMode = ReadingMode.None;

                if (readingMode == ReadingMode.None) {
                    isList = false;
                    if (line == "Tasks:") {
                        readingMode = ReadingMode.Tasks;
                    } else if (line == "DevMods:") {
                        readingMode = ReadingMode.DevMods;
                    } else if (line == "AutoExit:") {
                        readingMode = ReadingMode.AutoExit;
                    } else if (line == "CopyTasksPath:") {
                        readingMode = ReadingMode.CopyTasksPath;
                    } else if (line == "VanillaGameDir:") {
                        readingMode = ReadingMode.VanillaGameDir;
                    } else if (line == "ModdedGameDir:") {
                        readingMode = ReadingMode.ModdedGameDir;
                    }
                } else {
                    ReadData(toReturn, readingMode, line.Trim(), tasksFolder);
                    if (!isList) readingMode = ReadingMode.None;
                }
            }
        }
        return toReturn;
    }

    private static void ReadData(MutatumTasks tasks, ReadingMode mode, string line, string tasksFolder) {
        switch (mode) {
            case ReadingMode.Tasks:
                tasks.Tasks.Add(new Task(line));
                break;
            case ReadingMode.DevMods:
                tasks.DevModIds.Add(line);
                break;
            case ReadingMode.AutoExit:
                tasks.AutoExit = line switch {
                    "always" => AutoExitMode.Always,
                    "true" => AutoExitMode.OnSuccess,
                    _ => AutoExitMode.Never
                };
                break;
            case ReadingMode.CopyTasksPath:
                tasksCloneTargetPath = Path.Combine(tasksFolder, line);
                break;
            case ReadingMode.VanillaGameDir:
                tasks.VanillaGameDir = Path.Combine(tasksFolder, line);
                tasks.ModdedGameDir = Path.Combine(tasksFolder, line, "modded");
                tasks.ModsDir = Path.Combine(tasksFolder, line, "modded", "Mods");
                tasks.MappingsDir = Path.Combine(tasksFolder, line, "modded", "Mappings");
                break;
            case ReadingMode.ModdedGameDir:
                tasks.ModdedGameDir = Path.Combine(tasksFolder, line);
                tasks.ModsDir = Path.Combine(tasksFolder, line, "Mods");
                tasks.MappingsDir = Path.Combine(tasksFolder, line, "Mappings");
                break;
            default:
                break;
        }
    }

    private static void CloneTasksTxt(string path) {
        if (Directory.Exists(path)) {
            path = Path.Combine(path, "tasks.txt");
        } else {
            path = Path.ChangeExtension(path, ".txt");
        }
        if (File.Exists(path))
            File.Delete(path);
        string tasksFilePath = Path.Combine(Directory.GetCurrentDirectory(), TasksPath);
        using var file = File.CreateText(path);
        using (StreamReader st = new(tasksFilePath)) {
            bool commentOut = false;
            bool isList = false;
            string line;
            while ((line = st.ReadLine()) != null) {

            Write:
                if (!commentOut) {
                    if (line.TrimStart(' ').StartsWith("CopyTasksPath:")) commentOut = true;

                    if (commentOut) {
                        file.WriteLine("# " + line.TrimStart(' '));
                    } else
                        file.WriteLine(line);
                } else if (line.TrimStart(' ').StartsWith('#')) {
                    file.WriteLine(line);
                } else if (line.TrimStart(' ') == "") {
                    file.WriteLine(line);
                    commentOut = false;
                    isList = false;
                } else if (line.TrimStart(' ').StartsWith('*')) {
                    file.WriteLine("#" + line.TrimStart(' ')[1..]);
                    isList = true;
                } else if (!isList) {
                    file.WriteLine("# " + line.TrimStart(' '));
                    commentOut = false;
                } else {
                    commentOut = false;
                    isList = false;
                    goto Write;
                }
            }
        }
    }

    private enum ReadingMode {
        None,
        Tasks,
        DevMods,
        AutoExit,
        CopyTasksPath,
        VanillaGameDir,
        ModdedGameDir
    }
}

public enum AutoExitMode {
    Always,
    OnSuccess,
    Never
};

public class MutatumTasks(string tasksFolder) {
    public List<Task> Tasks = [];

    public string VanillaGameDir = tasksFolder;
    public string ModdedGameDir = Path.Combine(tasksFolder, "modded");
    public string ModsDir = Path.Combine(tasksFolder, "modded", "Mods");
    public string MappingsDir = Path.Combine(tasksFolder, "modded", "Mappings");

    public AutoExitMode AutoExit = AutoExitMode.Never;

    public List<string> DevModIds = [];
}

/// <summary>
/// Automates logic for parsing task arguments.
/// </summary>
public class TaskArgs {
    public string[] RawArgs;

    public TaskArgs(string[] rawArgs) {
        RawArgs = rawArgs;
    }

    public void ValidateArgs(string[] flags, string taskName) {
        // Holds the name (including dash) of the previous flag.
        string lastArgumentName = null;
        foreach (var item in RawArgs) {
            if (item.StartsWith("--")) {
                if (lastArgumentName != null) {
                    Console.WriteLine($"Missing argument value for flag '{lastArgumentName}' in '{taskName}' task.");
                    lastArgumentName = null;
                }

                if (flags.Contains(item)) {
                    continue;
                }
                Console.WriteLine($"Invalid Argument '{item}' for '{taskName}' task.");
                continue;
            }
            if (item.StartsWith("-")) {
                if (lastArgumentName != null) {
                    Console.WriteLine($"Missing argument value for flag '{lastArgumentName}' in '{taskName}' task.");
                    lastArgumentName = null;
                }

                if (flags.Contains(item)) {
                    lastArgumentName = item;
                    continue;
                }
                Console.WriteLine($"Invalid Argument '{item}' for '{taskName}' task.");
                continue;
            }

            if (lastArgumentName != null) {
                // This is an arbitrary value following a `-flag` argument marker.
                lastArgumentName = null;
                continue;
            }

            Console.WriteLine($"Unexpected argument '{item}' not following some argument `-flag` for '{taskName}' task.");
        }

        if (lastArgumentName != null) {
            // Missing value for this argument.
            Console.WriteLine($"Missing argument value for argument '{lastArgumentName}' at the end of the arguments for '{taskName}' task.");
        }
    }

    /// <summary>
    /// Gets the value (excluding quotes) of the argument following the provided `"-flag"`.
    /// Returns `""` if the flag isn't set.
    /// </summary>
    public string GetArgumentValue(string flag) {
        if (flag.StartsWith("--") || !flag.StartsWith("-")) {
            // Just prevent accidental use of this function on the wrong kind of flag.
            // Keeps the flag convention consistent.
            throw new Exception("GetArgumentValue() can only be called with flags that look like `-flag`");
        }

        bool isNext = false;
        foreach (var item in RawArgs) {
            if (isNext) {
                if (item.StartsWith("-")) {
                    // If it's followed immediately by another flag, that wasn't an argument.
                    return "";
                }
                return item.Trim(['"']);
            }
            if (item == flag) {
                isNext = true;
            }
        }

        return "";
    }

    public bool ContainsArg(string flag) {
        if (!flag.StartsWith("-")) {
            throw new Exception("ContainsArg() can only be called with flags that look like `--flag` or `-flag`");
        }
        return RawArgs.Contains(flag);
    }
}

public class Task {
    public Command Command;
    public TaskArgs Args;

    public Task(string line) {
        string[] items = line.Trim().Split(' ');
        List<string> argsList = [];

        if (!Commands.TryGetValue(items[0], out this.Command)) throw new Exception("The command specified at: " + line + " is invalid");

        bool isMultiArg = false;
        string collectedArguments = "";
        for (int i = 1; i < items.Length; i++) {
            if (isMultiArg) {
                collectedArguments += " " + items[i];

                if (!items[i].EndsWith('\"')) continue;
                isMultiArg = false;
                argsList.Add(collectedArguments);
                continue;
            }
            if (items[i].StartsWith('\"') && !items[i].EndsWith('\"')) {
                collectedArguments = items[i];
                isMultiArg = true;
                continue;
            }
            argsList.Add(items[i]);
        }
        Args = new TaskArgs([.. argsList]);
    }

    private static readonly Dictionary<string, Command> Commands = new() {
        { "strings", Command.Strings },
        { "intermediary", Command.Intermediary },
        { "devMerge", Command.MergeDev },
        { "merge", Command.Merge },
        { "newMod", Command.NewMod },
        { "export", Command.Export },
        { "copy", Command.Copy },
        { "run", Command.Run }
    };
}

public enum Command {
    Strings,
    Intermediary,
    MergeDev,
    Merge,
    NewMod,
    Export,
    Copy,
    Run,
}
