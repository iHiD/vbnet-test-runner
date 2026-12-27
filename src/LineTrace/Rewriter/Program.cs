using LineTrace;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Usage: LineTrace.Rewriter <assembly.dll> <LineTrace.Runtime.dll> <source file> <its name in the .pdb> [<folder of referenced assemblies>...]
// Rewrites the assembly and its .pdb in place, so that it reports each line of the source file as it runs.
var (assemblyPath, runtimePath, sourcePath, sourceName) = (args[0], args[1], args[2], args[3]);
var pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
if (!File.Exists(sourcePath) || !File.Exists(pdbPath)) return;

var resolver = new DefaultAssemblyResolver();
foreach (var folder in args.Skip(4).Where(Directory.Exists)) resolver.AddSearchDirectory(folder);

using var assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(assemblyPath)), new ReaderParameters
{
    ReadSymbols = true,
    SymbolStream = new MemoryStream(File.ReadAllBytes(pdbPath)),
    SymbolReaderProvider = new PortablePdbReaderProvider(),
    AssemblyResolver = resolver,
    ReadingMode = ReadingMode.Immediate,
});
var module = assembly.MainModule;

// MSBuild runs this again when the compiler had nothing to do, and the assembly must only be rewritten once.
if (module.GetMemberReferences().Any(m => m.DeclaringType.FullName == "LineTrace.Trace")) return;

using var runtime = AssemblyDefinition.ReadAssembly(runtimePath);
var rewriter = new MethodRewriter(module, runtime.MainModule, sourcePath, sourceName);
// A Module's variables are set by its Shared constructor, which .NET runs when the program first uses one of them.
// Tracing it would show the variable's line in the middle of the line that used it.
var methods = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody && !(m.IsConstructor && m.IsStatic)).ToList();
foreach (var method in methods) rewriter.Rewrite(method);

assembly.Write(assemblyPath, new WriterParameters { WriteSymbols = true, SymbolWriterProvider = new PortablePdbWriterProvider() });
