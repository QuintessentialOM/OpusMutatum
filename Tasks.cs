using Mono.Cecil;
using OpusMutatum.Merging;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace OpusMutatum;
public static class Tasks {

    public static void HandleSetVar(TaskArgs args, TaskContext context) {
        args.ValidateArgs(["-name", "-value"], "strings");
        string name = args.GetArgumentValue("-name", context);
        string value = args.GetArgumentValue("-value", context);

        if (name != "" && name.All(c => c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_')) {
            context.SetVariableValue(name, value);
        } else {
            Console.WriteLine($"Variable name \"{name}\" is not valid, will not be assigned.");
        }
    }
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

        if (!File.Exists("steam_appid.txt")){
            var file = File.CreateText("steam_appid.txt");
            file.Write("558990");
            file.Flush();
            file.Close();
        }
        string[] dependecyDlls = [
            "libogg-0.dll",
            "libpng16-16.dll",
            "libvorbis-0.dll",
            "libvorbisfile.dll",
            "Renderer_D3D11.dll",
            "SDL2.dll",
            "SDL2_image.dll",
            "steam_api64.dll"
        ];
        foreach (var file in dependecyDlls) {
            if (!File.Exists(Path.Combine(Globals.PathToOutput, file)) && File.Exists(file))
                File.Copy(file, Path.Combine(Globals.PathToOutput, file));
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

    public static void HandleMergeDev(TaskArgs args, TaskContext context) {
        args.ValidateArgs(["--onlyOnChange", "--mergeXML", "-id", "-nameOverride"], "devMerge");
        string modId = args.GetArgumentValue("-id", context);
        string nameOverride = args.GetArgumentValue("-nameOverride", context);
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

    public static void HandleRun(TaskArgs args, TaskContext context) {
        args.ValidateArgs(["-args", "--attachDebugger"], "run");
        RunDebugger gameDebugger = new();
        if (args.ContainsArg("-args")) {
            gameDebugger.runArgs = args.GetArgumentValue("-args", context).Split([' ']);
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

    public static void HandleCopy(TaskArgs args, TaskContext context) {
        args.ValidateArgs(["-from", "-to", "-toMod", "--strict"], "copy");

        string pathTo = args.GetArgumentValue("-to", context);
        if (args.ContainsArg("-toMod")) {
            if (args.ContainsArg("-to")) {
                Console.WriteLine("The argument '-toMod' overwrites the argument '-to' in 'copy' task");
            }
            pathTo = Path.Combine(Globals.Tasks.ModsDir, args.GetArgumentValue("-toMod", context));
        }
        string pathFrom = args.GetArgumentValue("-from", context);
        bool strict = args.ContainsArg("--strict");

        if (pathFrom == "" || pathTo == "") {
            Console.WriteLine("Both -to and -from have to be specified for the 'copy' task.");
            return;
        }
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

    public static void HandleNewMod(TaskArgs args, TaskContext context) {
        args.ValidateArgs(["-name"], "newMod");
        string name = args.GetArgumentValue("-name", context);

        if (name == "") {
            Console.WriteLine("Mod folder name has to be specified with -name for the 'newMod' task.");
            return;
        }

        string path = Path.Combine(Globals.Tasks.ModsDir, name);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        Console.WriteLine("Creating Mod: " + name);
        Directory.CreateDirectory(path);
    }

    public static void HandleExport(TaskArgs args, TaskContext context) {
        args.ValidateArgs(["-name", "-outputPath"], "export");
        string name = args.GetArgumentValue("-name", context);
        string outputPath = args.GetArgumentValue("-outputPath", context);

        if (name == "") {
            Console.WriteLine("Mod folder name has to be specified with -name for the 'export' task.");
            return;
        }
        if (outputPath == "") {
            Console.WriteLine("Output path has to be specified with -outputPath for the 'export' task.");
            return;
        }

        var task = System.Threading.Tasks.Task.Run(async () => {
            string path = Path.Combine(outputPath, name);
            string modPath = Path.Combine(Globals.Tasks.ModsDir, name);
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            Console.WriteLine("[Exporter] Started exporting mod: " + name);
            Directory.CreateDirectory(path);
            try {

                var allDirectories = Directory.GetDirectories(modPath, "*", SearchOption.AllDirectories);
                foreach (string dir in allDirectories) {
                    string dirToCreate = dir.Replace(modPath, path);
                    Directory.CreateDirectory(dirToCreate);
                }
                var allFiles = Directory.GetFiles(modPath, "*.*", SearchOption.AllDirectories);
                foreach (string filePath in allFiles) {
                    File.Copy(filePath, filePath.Replace(modPath, path), true);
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

                string zipPath = Path.Combine(outputPath, name + "_" + mod.Version.ToString() + ".zip");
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
