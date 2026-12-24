using Mono.Cecil;
using OpusMutatum.Merging;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace OpusMutatum;
public static class Tasks {
    public static void HandleStrings(TaskArgs args) {
        args.ValidateArgs(["--onlyOnChange"], "strings");
        bool onlyOnChange = args.ContainsArg("--onlyOnChange");

        string stringDumpingDir = Path.Combine(Globals.PathToOutput, StringDumping.PathToStringDumping);
        string stringDumperPath = Path.Combine(stringDumpingDir, "StringDumper_Lightning.exe");
        Directory.CreateDirectory(stringDumpingDir);

        if (onlyOnChange && GuidUtils.SameMvidAssemblies(Globals.PathToLightningExe, stringDumperPath)) {
            Console.WriteLine("Found cache, skipping string dumping.");
            return;
        }
        if (!Globals.TryLoadLightningExe(out AssemblyDefinition lightningExe))
            return;

        Console.WriteLine("Dumping strings...");
        StringDumping.EnsureDependenciesPresent(stringDumpingDir);

        Console.WriteLine("Creating string dumper...");
        StringDumping.CreateStringDumper(lightningExe, stringDumperPath);

        Console.WriteLine("Running string dumper...");
        StringDumping.RunStringDumperAndAddPath(stringDumperPath);

        Console.WriteLine();
    }

    public static void HandleIntermediarySteps(TaskArgs args) {
        args.ValidateArgs(["--onlyOnChange"], "intermediary");
        bool onlyOnChange = args.ContainsArg("--onlyOnChange");

        HandleCoreify(onlyOnChange);
        HandleDependencies();

        HandleIntermediary(onlyOnChange);
        Console.WriteLine();
        HandleNamed(onlyOnChange);    // TODO don't skip this step when mappings change, add MergeModder.PrePatchAssembly() step.
    }

    private static void HandleCoreify(bool onlyOnChange) {
        if (!File.Exists(Globals.PathToLightningExe)) {
            Console.WriteLine("Failed to find Lightning.exe!");
            return;
        }
        if (onlyOnChange && GuidUtils.SameMvidAssemblies(Globals.PathToLightningExe, Path.Combine(Globals.PathToOutput, Globals.PathToLightning))) {
            Console.WriteLine("Found cache, skipping coreification.");
            return;
        }

        Console.WriteLine("Coreifying Lightning.exe...");
        Coreification.Coreify(Globals.PathToLightningExe, Path.Combine(Globals.PathToOutput, Globals.PathToLightning));

        Console.WriteLine();
    }

    private static void HandleDependencies() {
        Console.WriteLine("Setting up native libraries...");
        DependencyHandling.SetupNativeLibs();

        Console.WriteLine("Creating symlinks...");
        ContentHandling.CreateContentSymlinks();

        // steam is stupid and looks in cwd instead of where the executable is
        if (!File.Exists("steam_appid.txt")){
            var file = File.CreateText("steam_appid.txt");
            file.Write("558990");
            file.Flush();
            file.Close();
        }
        
        // todo: handle this better
        string[] dependencyDlls = [
            "libogg-0.dll",
            "libpng16-16.dll",
            "libvorbis-0.dll",
            "libvorbisfile.dll",
            "Renderer_D3D11.dll",
            "SDL2.dll",
            "SDL2_image.dll",
            "steam_api64.dll"
        ];
        foreach (var file in dependencyDlls) {
            string dependencyPath = Path.Combine(Globals.Tasks.VanillaGameDir, file);
            if (!File.Exists(Path.Combine(Globals.PathToOutput, file)) && File.Exists(dependencyPath))
                File.Copy(dependencyPath, Path.Combine(Globals.PathToOutput, file));
        }
        Console.WriteLine();
    } // TODO: add caching

    private static void HandleIntermediary(bool onlyOnChange) {
        // TODO: MonoMod relinking?
        if (onlyOnChange && GuidUtils.SameMvidAssemblies(Path.Combine(Globals.PathToOutput, Globals.PathToIntermediaryLightning), Path.Combine(Globals.PathToOutput, Globals.PathToLightning))) {
            Console.WriteLine("Found cache, skipping intermediary assembly generation.");
            return;
        }
        if (!Globals.TryLoadLightning(out AssemblyDefinition lightning))
            return;

        Console.WriteLine("Generating intermediary assembly...");
        Remapping.RemapToIntermediary(lightning);

        lightning.Write(Path.Combine(Globals.PathToOutput, Globals.PathToIntermediaryLightning));
        Console.WriteLine();
    }

    public static void HandleMerge(TaskArgs args) {
        args.ValidateArgs(["--onlyOnChange", "--mergeXML", "--asNamed"], "merge");
        bool onlyOnChange = args.ContainsArg("--onlyOnChange");
        bool asNamed = args.ContainsArg("--asNamed");
        bool mergeXML = args.ContainsArg("--mergeXML");

        ModLoader.LoadMods(); // TODO: add caching
        Console.WriteLine();
        var dllPaths = ModLoader.DllPaths;

        string asmFrom = Path.Combine(Globals.PathToOutput, asNamed ? Globals.PathToNamedLightning : Globals.PathToIntermediaryLightning);
        string moddedLightningPath = Path.Combine(Globals.PathToOutput, Globals.PathToModdedLightning);

        if (onlyOnChange && GuidUtils.SameMvidAssemblies([.. dllPaths.Values, asmFrom], moddedLightningPath)) {
            Console.WriteLine("Found cache, skipping modded assembly generation.");
            return;
        }

        Patching.RunMerge(asmFrom, moddedLightningPath, dllPaths: dllPaths, true, false, mergeXML);

        Console.WriteLine();
    }

    public static void HandleMergeDev(TaskArgs args) {
        args.ValidateArgs(["--onlyOnChange", "--mergeXML", "-id", "-nameOverride"], "devMerge");
        string modId = args.GetArgumentValue("-id");
        string nameOverride = args.GetArgumentValue("-nameOverride");
        bool onlyOnChange = args.ContainsArg("--onlyOnChange");
        bool mergeXML = args.ContainsArg("--mergeXML");

        if (modId == "") {
            Console.WriteLine("Mod id has to be specified with -id for the 'devMerge' task.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine("Generating development assembly...");
        var dllPaths = ModLoader.GetDevMods(modId, [modId, .. Globals.Tasks.DevModIds], true);

        string asmFrom = Path.Combine(Globals.PathToOutput, Globals.PathToNamedLightning);
        string devLightningPath = Path.Combine(Globals.PathToOutput, nameOverride == "" ? "DevLightning.dll" : nameOverride);

        if (onlyOnChange && GuidUtils.SameMvidAssemblies([.. dllPaths.Values, asmFrom], devLightningPath)) {
            Console.WriteLine("Found cache, skipping development assembly generation.");
            return;
        }

        Patching.RunMerge(asmFrom, devLightningPath, dllPaths: dllPaths, true, true, mergeXML);
        Console.WriteLine();
    }

    public static void HandleNamed(bool onlyOnChange) {
        // take IntermediaryLightning.exe, remap to named (no merged quintessential)
        //if (onlyOnChange && GuidUtils.SameMvidAssemblies(Path.Combine(Globals.PathToOutput, Globals.PathToIntermediaryLightning), Path.Combine(Globals.PathToOutput, Globals.PathToNamedLightning))) {
        //    Console.WriteLine("Found cache, skipping named assembly generation.");
        //    return;
        //}
        if (!Globals.TryLoadIntermediaryLightning(out AssemblyDefinition intermediaryLightning))
            return;

        Console.WriteLine("Generating named assembly...");

        Guid sourceVersionId = intermediaryLightning.GetMvid();
        Guid? previousVersionId = null;
        if (onlyOnChange && File.Exists(Path.Combine(Globals.PathToOutput, Globals.PathToNamedLightning))) {
            previousVersionId = GuidUtils.MergeAssemblyMvids([Path.Combine(Globals.PathToOutput, Globals.PathToNamedLightning)]);
        }

        bool wasRemapped = Remapping.RemapToNamed(intermediaryLightning, previousVersionId: previousVersionId, sourceVersionId: sourceVersionId);

        if(wasRemapped)
            intermediaryLightning.Write(Path.Combine(Globals.PathToOutput, Globals.PathToNamedLightning));
        Console.WriteLine();
    }

    public static void HandleRun(TaskArgs args) {
        args.ValidateArgs(["-args", "--attachDebugger"], "run");
        RunDebugger gameDebugger = new();
        if (args.ContainsArg("-args")) {
            gameDebugger.runArgs = args.GetArgumentValue("-args").Split([' ']);
        }
        if (args.ContainsArg("--attachDebugger")) {
            gameDebugger.attachDebugger = true;
        }

        string pathToIntermediary = Path.Combine(Globals.PathToOutput, Globals.PathToIntermediaryLightning);
        string pathToModded = Path.Combine(Globals.PathToOutput, Globals.PathToModdedLightning);

        string target = File.Exists(pathToModded)
            ? pathToModded
            : File.Exists(pathToIntermediary)
                ? pathToIntermediary
                : null;
        if (target is null) {
            Console.WriteLine("Failed to find target to run!");
            return;
        }

        Console.WriteLine($"Running {Path.GetFileName(target)}...");

        DependencyHandling.SetupNativeLibLoading();
        AppHosting.RunAssembly(target, gameDebugger.runArgs, debugger: gameDebugger, throwOnInternalError: true);
    }

    public static void HandleCopy(TaskArgs args) {
        args.ValidateArgs(["-from", "-to", "-toMod", "--strict"], "copy");

        string pathTo = args.GetArgumentValue("-to");
        if (args.ContainsArg("-toMod")) {
            if (args.ContainsArg("-to")) {
                Console.WriteLine("The argument '-toMod' overwrites the argument '-to' in 'copy' task");
            }
            pathTo = Path.Combine(Globals.Tasks.ModsDir, args.GetArgumentValue("-toMod"));
        }
        string pathFrom = args.GetArgumentValue("-from");
        bool strict = args.ContainsArg("--strict");

        if (pathFrom == "" || pathTo == "") {
            Console.WriteLine("Both -to and -from have to be specified for the 'copy' task.");
            return;
        }
        
        string tasksFolder = Path.GetDirectoryName(Path.Combine(Directory.GetCurrentDirectory(), TaskParser.TasksPath));
        pathFrom = Path.Combine(tasksFolder, pathFrom);
        pathTo = Path.Combine(tasksFolder, pathTo);
        
        if (!Directory.Exists(pathTo)) {
            Directory.CreateDirectory(pathTo);
        }

        if (Directory.Exists(pathFrom)) {
            string pathWDir = Path.Combine(pathTo, Path.GetFileName(pathFrom));
            if (!Directory.Exists(pathWDir)) Directory.CreateDirectory(pathWDir);
            Console.WriteLine($"Copying directory: {pathFrom}");
            var allDirectories = Directory.GetDirectories(pathFrom, "*", SearchOption.AllDirectories);

            foreach (string dir in allDirectories) {
                string dirToCreate = dir.Replace(pathFrom, pathWDir);
                Directory.CreateDirectory(dirToCreate);
            }
            var allFiles = Directory.GetFiles(pathFrom, "*.*", SearchOption.AllDirectories);
            foreach (string filePath in allFiles) {
                File.Copy(filePath, filePath.Replace(pathFrom, pathWDir), true);
            }
        } else if (File.Exists(pathFrom)) {
            Console.WriteLine($"Copying file: {pathFrom}");
            File.Copy(pathFrom, Path.Combine(pathTo, Path.GetFileName(pathFrom)), overwrite: true);
            if (!strict && Path.GetExtension(pathFrom) == ".dll") {
                pathFrom = Path.ChangeExtension(pathFrom, ".xml");
                if (File.Exists(pathFrom)) {
                    Console.WriteLine($"Copying file: {pathFrom}");
                    File.Copy(pathFrom, Path.Combine(pathTo, Path.GetFileName(pathFrom)), overwrite: true);
                }
            }
        } else {
            Console.WriteLine($"Found nothing at '{pathFrom}' can't copy.");
        }
    }

    public static void HandleNewMod(TaskArgs args) {
        args.ValidateArgs(["-name"], "newMod");
        string name = args.GetArgumentValue("-name");

        if (name == "") {
            Console.WriteLine("Mod folder name has to be specified with -name for the 'newMod' task.");
            return;
        }

        string path = Path.Combine(Globals.Tasks.ModsDir, name);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        Console.WriteLine("Creating Mod: " + name);
        Directory.CreateDirectory(path);
    }

    public static void HandleExport(TaskArgs args) {
        args.ValidateArgs(["-name", "-outputPath", "-outputName", "-only"], "export");
        string name = args.GetArgumentValue("-name");
        string outputPath = args.GetArgumentValue("-outputPath");
        string outputName = args.GetArgumentValue("-outputName");
        string only = args.GetArgumentValue("-only");
        if (name == "") {
            Console.WriteLine("Mod folder name has to be specified with -name for the 'export' task.");
            return;
        }
        if (outputPath == "") {
            Console.WriteLine("Output path has to be specified with -outputPath for the 'export' task.");
            return;
        }

        var task = System.Threading.Tasks.Task.Run(async () => {
            string tasksFolder = Path.GetDirectoryName(Path.Combine(Directory.GetCurrentDirectory(), TaskParser.TasksPath));
            outputPath = Path.Combine(tasksFolder, outputPath);
            
            string path = Path.Combine(outputPath, name);
            string modPath = Path.Combine(Globals.Tasks.ModsDir, name);
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            Console.WriteLine("[Exporter] Started exporting mod: " + name);
            Directory.CreateDirectory(path);
            try {
                var allFiles = Directory.GetFiles(modPath, "*.*", SearchOption.AllDirectories);
                HashSet<string> copiedFiles = [];
                
                // mediocre glob parser because i don't want to pull in a random extension library
                string[] globs = (only ?? "**/*.*").Replace("\\", "/").Split(";");
                foreach (string glob in globs) {
                    if (string.IsNullOrEmpty(glob))
                        continue;

                    string[] parts = glob.Split("/");
                    string[] matchDirectories = parts[..^1]; string matchFileName = parts[^1];
                    bool matchExtraDirectories = false;
                    if (matchDirectories.Length >= 1 && matchDirectories[^1] == "**") {
                        matchDirectories = matchDirectories[..^1];
                        matchExtraDirectories = true;
                    }
                    
                    foreach (string filePath in allFiles) {
                        if (copiedFiles.Contains(filePath))
                            continue;
                        
                        string relativeFilePath = Path.GetRelativePath(modPath, filePath);
                        string directory = Path.GetDirectoryName(relativeFilePath);
                        string fileName = Path.GetFileName(relativeFilePath);

                        string[] directories = string.IsNullOrEmpty(directory) ? [] : directory.Split(Path.DirectorySeparatorChar);
                        bool matchesDirectory = true;
                        for (int i = 0; i < matchDirectories.Length; i++) {
                            if (i < directories.Length && directories[i].MatchesWithWildcards(matchDirectories[i]))
                                continue;
                            
                            matchesDirectory = false;
                            break;
                        }
                        if (!matchExtraDirectories && directories.Length > matchDirectories.Length)
                            matchesDirectory = false;
                        bool matchesFilename = fileName.MatchesWithWildcards(matchFileName);
                        if (!matchesDirectory || !matchesFilename)
                            continue;
                        
                        string newFilePath = Path.Combine(path, relativeFilePath);
                        Directory.CreateDirectory(Path.GetDirectoryName(newFilePath));
                        File.Copy(filePath, newFilePath, true);
                        
                        copiedFiles.Add(filePath);
                    }
                }

                ModMeta mod;
                string metaPath = Path.Combine(path, ModLoader.modMetaFileName);
                if (File.Exists(metaPath)) {
                    using StreamReader reader = new(metaPath);
                    mod = DataSerializer.Deserialize<ModMeta>(metaPath);
                } else
                    throw new Exception(ModLoader.modMetaFileName + " wasn't found in mod: " + name);
                if (mod.DLL != "" && mod.Mappings != "Intermediary") {
                    if (mod.Mappings != "" && mod.Mappings != Remapping.GetNamedMappingsVersion().ToString())
                        throw new Exception("Unable to export mod with set mapping version'" + mod.Mappings + "'");
                    // Handle dll
                    string sourceDllPath = Path.Combine(modPath, mod.DLL);
                    string destinationDllPath = Path.Combine(path, mod.DLL);
                    if (File.Exists(sourceDllPath) && Path.GetExtension(sourceDllPath) == ".dll") {
                        Globals.TryLoadAssemblyDef(sourceDllPath, out var assembly, false);
                        Remapping.RemapNamedToIntermediary(assembly, false);
                        //Remapping.RemapToNamed(assembly, false);
                        if (File.Exists(destinationDllPath)) File.Delete(destinationDllPath);
                        assembly.Write(destinationDllPath);

                        // Handle xml
                        string xmlPath = Path.ChangeExtension(sourceDllPath, ".xml");
                        if (File.Exists(xmlPath)) {
                            var xml = XDocument.Load(xmlPath);
                            xml = Remapping.BackmapXmlDocument(xml, false);
                            xml.Save(Path.ChangeExtension(destinationDllPath, ".xml"));
                        }
                    }
                    mod.Mappings = "Intermediary";
                }
                if (File.Exists(metaPath))
                    File.Delete(metaPath);
                mod.Serialize(metaPath);

                string zipName = (outputName ?? name + "_{version}.zip").Replace("{version}", mod.Version.ToString());
                string zipPath = Path.Combine(outputPath, zipName);
                if (File.Exists(zipPath)) File.Delete(zipPath);
                ZipFile.CreateFromDirectory(path, zipPath);
                Console.WriteLine("[Exporter] Finished mod: " + name);
            } catch (Exception e) {
                Console.WriteLine("[Exporter] Failed to export Mod: " + name + "\n" + e);
            } finally {
                Directory.Delete(path, true);
            }
        });
        Globals.ConcurrentTasks.Add(task);
    }
}
