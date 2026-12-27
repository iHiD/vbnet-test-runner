using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace LineTrace;

// Inserts calls to LineTrace.Trace into one method of a compiled Visual Basic program at a time:
//   - at the start, to open a frame;
//   - at each mark in the debug information where a source line begins (a "sequence point"),
//     to report the variables and then the line;
//   - before each return, to report the variables one last time and close the frame.
internal sealed class MethodRewriter
{
    readonly ModuleDefinition module;
    readonly TypeReference frameType;
    readonly FieldReference off;
    readonly MethodReference enter, enterFor, variable, captured, line, leave;
    readonly string sourceName;
    readonly string[] source;
    readonly Dictionary<int, int> loops;

    internal MethodRewriter(ModuleDefinition module, ModuleDefinition runtime, string sourcePath, string sourceName)
    {
        this.module = module;
        this.sourceName = sourceName;
        source = File.ReadAllLines(sourcePath);
        loops = Loops(source);
        var trace = runtime.GetType("LineTrace.Trace");
        MethodReference Import(string name) => module.ImportReference(trace.Methods.Single(m => m.Name == name));
        frameType = module.ImportReference(runtime.GetType("LineTrace.Frame"));
        off = module.ImportReference(trace.Fields.Single(f => f.Name == "Off"));
        (enter, enterFor, variable, captured, line, leave) = (Import("Enter"), Import("EnterFor"), Import("Var"), Import("Captured"), Import("Line"), Import("Leave"));
    }

    internal bool Rewrite(MethodDefinition method)
    {
        var points = method.DebugInformation.SequencePoints
            .Where(p => !p.IsHidden && p.Document.Url == sourceName)
            .ToDictionary(p => p.Offset);
        // The compiler writes some methods itself, such as the two halves of an automatic property.
        // The MoveNext of an iterator or an async method is also marked as written by it, and it belongs to a hidden class.
        var written = method.CustomAttributes.Any(a => a.AttributeType.Name == "CompilerGeneratedAttribute");
        if (points.Count == 0 || (written && !IsGenerated(method.DeclaringType))) return false;

        var body = method.Body;
        body.SimplifyMacros();
        var il = body.GetILProcessor();
        var frame = new VariableDefinition(frameType);
        body.Variables.Add(frame);

        var locals = NamedLocals(method.DebugInformation.Scope, body).ToList();
        var closure = method.HasThis && IsGenerated(method.DeclaringType) ? SelfType(method.DeclaringType) : null;
        var resumable = closure is not null && method.Name == "MoveNext";
        // A Function holds its result in a hidden variable named after itself, and a Property's Get does the same.
        var result = method.ReturnType.MetadataType == MetadataType.Void ? null : Regex.Replace(method.Name, "^get_", "");

        // A variable that is in scope but not yet assigned holds a zero or a null,
        // so it is reported only where every route to that place has stored to it.
        var assigned = Assignment.Before(body);
        bool Stored(object target, int offset) => assigned.TryGetValue(offset, out var targets) && targets.Contains(target);

        // An iterator or async method is entered part way through each time it resumes, so that
        // rule can't follow it. Its variables are fields, each with a recorded range of
        // instructions. A field is reported inside its range, after the first code that stores to it.
        var ranges = method.CustomDebugInformations.OfType<StateMachineScopeDebugInformation>().SelectMany(d => d.Scopes).ToList();
        var fieldStores = body.Instructions.Where(i => i.OpCode.Code == Code.Stfld).Select(i => (i.Offset, ((FieldReference)i.Operand).Name)).ToList();
        bool FieldLive(string name, int slot, int offset) =>
            slot <= ranges.Count && ranges[slot - 1].Start.Offset <= offset &&
            (ranges[slot - 1].End.IsEndOfMethod || offset < ranges[slot - 1].End.Offset) &&
            fieldStores.Any(s => s.Offset < offset && s.Name == name);

        List<Instruction> Snapshot(int offset)
        {
            var code = new List<Instruction>();
            void Report(string name, List<Instruction> load, TypeReference type, bool inClosure)
            {
                if (type is ByReferenceType byRef)
                {
                    type = byRef.ElementType;
                    load.Add(il.Create(OpCodes.Ldobj, type));
                }
                if (type.IsPointer || type.IsFunctionPointer || IsByRefLike(type)) return;

                // When a lambda uses a variable, the compiler moves it into a field of a hidden class,
                // so `total` becomes the field "$VB$Local_total" of a class such as "_Closure$__4-0".
                if (IsClosure(type) && type.Resolve() is { } hidden)
                {
                    foreach (var field in hidden.Fields.Where(f => !f.IsStatic && (inClosure || Stored(f.Name, offset))))
                    {
                        var load2 = new List<Instruction>([.. load.Select(Copy), il.Create(OpCodes.Ldfld, FieldOn(field, type))]);
                        var fieldType = Substitute(field.FieldType, type);
                        if (IsClosure(fieldType)) Report(field.Name, load2, fieldType, inClosure);
                        else if (Captured(field.Name) is { } captured) Report(captured, load2, fieldType, inClosure);
                    }
                    return;
                }
                // The compiler adds names of its own, which start with "$".
                if (!Regex.IsMatch(name, @"^\p{L}\w*$") || string.Equals(name, result, StringComparison.OrdinalIgnoreCase)) return;
                code.Add(il.Create(OpCodes.Ldloc, frame));
                code.Add(il.Create(OpCodes.Ldstr, name));
                code.AddRange(load);
                code.Add(il.Create(OpCodes.Call, new GenericInstanceMethod(inClosure && !resumable ? captured : variable) { GenericArguments = { type } }));
            }

            foreach (var parameter in method.Parameters)
                Report(parameter.Name, [il.Create(OpCodes.Ldarg, parameter)], parameter.ParameterType, false);
            foreach (var (local, name, start, end) in locals)
                if (start <= offset && offset < end && Stored(local, offset))
                    Report(name, [il.Create(OpCodes.Ldloc, local)], local.VariableType, false);

            // Inside a lambda, an iterator or an async method, the variables are fields of `this`.
            // "$VB$ResumableLocal_total$2" is the compiler's name for a local called "total" that it moved there,
            // into the iterator's or async method's slot 2.
            if (closure is not null)
                foreach (var field in method.DeclaringType.Fields.Where(f => !f.IsStatic))
                {
                    List<Instruction> load = [il.Create(OpCodes.Ldarg, body.ThisParameter), il.Create(OpCodes.Ldfld, FieldOn(field, closure))];
                    var moved = Regex.Match(field.Name, @"^\$VB\$ResumableLocal_(\w+)\$(\d+)$");
                    if (moved.Success)
                    {
                        if (FieldLive(field.Name, int.Parse(moved.Groups[2].Value) + 1, offset)) Report(moved.Groups[1].Value, load, field.FieldType, true);
                    }
                    else if (IsClosure(field.FieldType)) Report(field.Name, load, field.FieldType, true);
                    else if (Captured(field.Name) is { } captured) Report(captured, load, field.FieldType, true);
                }
            return code;
        }

        foreach (var instruction in body.Instructions.ToList())
        {
            var code = new List<Instruction>();
            if (points.TryGetValue(instruction.Offset, out var point))
            {
                code.AddRange(Snapshot(instruction.Offset));
                if (Step(point) is { } step)
                {
                    code.Add(il.Create(OpCodes.Ldloc, frame));
                    code.Add(il.Create(OpCodes.Ldc_I4, step));
                    code.Add(il.Create(OpCodes.Call, line));
                }
            }
            if (instruction.OpCode.Code == Code.Ret)
            {
                // An iterator or async method also returns each time it pauses, and it clears its variables when it ends.
                if (!resumable) code.AddRange(Snapshot(instruction.Offset));
                code.Add(il.Create(OpCodes.Ldloc, frame));
                code.Add(il.Create(OpCodes.Call, leave));
            }
            if (code.Count > 0) InsertBefore(il, instruction, code);
        }

        var first = body.Instructions[0];
        if (resumable && !closure!.IsValueType)
        {
            il.InsertBefore(first, il.Create(OpCodes.Ldarg, body.ThisParameter));
            il.InsertBefore(first, il.Create(OpCodes.Call, enterFor));
        }
        else il.InsertBefore(first, il.Create(OpCodes.Call, enter));
        il.InsertBefore(first, il.Create(OpCodes.Stloc, frame));

        body.OptimizeMacros();
        return true;
    }

    // Branches, exception handlers and the debug information all point at instruction objects.
    // So the existing object becomes the first inserted instruction, and a copy of it goes
    // after the inserted code. Everything that pointed at the old instruction now reaches the new code first.
    void InsertBefore(ILProcessor il, Instruction target, List<Instruction> code)
    {
        var copy = Copy(target);
        // Once tracing has stopped, the inserted code is skipped, so the rest of a long run costs little.
        (target.OpCode, target.Operand) = (OpCodes.Ldsfld, off);
        var previous = target;
        foreach (var instruction in code.Prepend(il.Create(OpCodes.Brtrue, copy)).Append(copy))
        {
            il.InsertAfter(previous, instruction);
            previous = instruction;
        }
    }

    static Instruction Copy(Instruction instruction)
    {
        var copy = Instruction.Create(OpCodes.Nop);
        (copy.OpCode, copy.Operand) = (instruction.OpCode, instruction.Operand);
        return copy;
    }

    static IEnumerable<(VariableDefinition Local, string Name, int Start, int End)> NamedLocals(ScopeDebugInformation? scope, MethodBody body)
    {
        if (scope is null) yield break;
        var end = scope.End.IsEndOfMethod ? int.MaxValue : scope.End.Offset;
        foreach (var variable in scope.Variables)
            yield return (body.Variables[variable.Index], variable.Name, scope.Start.Offset, end);
        foreach (var local in scope.Scopes.SelectMany(s => NamedLocals(s, body)))
            yield return local;
    }

    // Visual Basic marks the line that starts a Sub or Function, and each line that ends a block, such as `End If`.
    // Variables are still reported there, but no line.
    // `Next` adds to the loop's counter or moves to the next item, so it reports the line of its `For` again.
    int? Step(SequencePoint point)
    {
        var text = point.StartLine == point.EndLine
            ? source[point.StartLine - 1][(point.StartColumn - 1)..(point.EndColumn - 1)]
            : source[point.StartLine - 1][(point.StartColumn - 1)..];
        if (Regex.IsMatch(text, @"^Next\b", RegexOptions.IgnoreCase) && loops.TryGetValue(point.StartLine, out var loop)) return loop;
        if (Regex.IsMatch(text, @"^(End\b.*|Next\b.*|Loop|Else|Case Else|Do|Try|Finally)$", RegexOptions.IgnoreCase)) return null;
        if (Regex.IsMatch(text, @"^((Public|Private|Friend|Protected|Shared|Overrides|Overridable|NotOverridable|Overloads|Shadows|Async|Iterator|Static|Partial)\s+)*(Sub|Function|Get|Set)\b", RegexOptions.IgnoreCase)) return null;
        return point.StartLine;
    }

    // The line of each `Next`, and the line of the `For` or `For Each` it ends.
    static Dictionary<int, int> Loops(string[] source)
    {
        var loops = new Dictionary<int, int>();
        var open = new Stack<int>();
        for (var i = 0; i < source.Length; i++)
        {
            if (Regex.IsMatch(source[i], @"^\s*For\b", RegexOptions.IgnoreCase)) open.Push(i + 1);
            var next = Regex.Match(source[i], @"^\s*Next\b(.*)$", RegexOptions.IgnoreCase);
            if (!next.Success) continue;
            // `Next j, i` ends two loops at once, and reports the inner one.
            var ends = Math.Max(1, next.Groups[1].Value.Split(',').Count(n => n.Trim().Length > 0));
            for (var end = 0; end < ends && open.Count > 0; end++)
            {
                var start = open.Pop();
                if (end == 0) loops[i + 1] = start;
            }
        }
        return loops;
    }

    // "$VB$Local_total" is the field that holds a variable called "total" that a lambda uses.
    static string? Captured(string field) =>
        Regex.Match(field, @"^\$VB\$Local_(\w+)$") is { Success: true } moved ? moved.Groups[1].Value : null;

    static bool IsClosure(TypeReference type) => type.Name.StartsWith("_Closure$__");

    // Lambdas live in classes named like "_Closure$__4-0", and iterators and async methods in ones like "VB$StateMachine_2_Evens".
    static bool IsGenerated(TypeDefinition type) => type.Name.Contains('$');

    static bool IsByRefLike(TypeReference type) =>
        type.Resolve()?.CustomAttributes.Any(a => a.AttributeType.Name == "IsByRefLikeAttribute") == true;

    static TypeReference SelfType(TypeDefinition type)
    {
        if (!type.HasGenericParameters) return type;
        var self = new GenericInstanceType(type);
        foreach (var parameter in type.GenericParameters) self.GenericArguments.Add(parameter);
        return self;
    }

    FieldReference FieldOn(FieldDefinition field, TypeReference owner) =>
        new(field.Name, module.ImportReference(field.FieldType), owner);

    // A field of Hidden<T> declared as T has the type `int` when it is read through Hidden<int>.
    static TypeReference Substitute(TypeReference type, TypeReference owner) => type switch
    {
        GenericParameter { Type: GenericParameterType.Type } p when owner is GenericInstanceType o => o.GenericArguments[p.Position],
        ArrayType a => new ArrayType(Substitute(a.ElementType, owner), a.Rank),
        GenericInstanceType g => Instance(g, owner),
        _ => type,
    };

    static GenericInstanceType Instance(GenericInstanceType type, TypeReference owner)
    {
        var instance = new GenericInstanceType(type.ElementType);
        foreach (var argument in type.GenericArguments) instance.GenericArguments.Add(Substitute(argument, owner));
        return instance;
    }
}
