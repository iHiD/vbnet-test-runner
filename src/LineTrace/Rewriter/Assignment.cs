using Mono.Cecil.Cil;

namespace LineTrace;

internal static class Assignment
{
    // For each instruction (by offset), the locals and closure fields that every route
    // to it has stored to. A local is a VariableDefinition and a field is its name.
    internal static Dictionary<int, HashSet<object>> Before(MethodBody body)
    {
        var before = new Dictionary<Instruction, HashSet<object>>();
        var work = new Stack<Instruction>();

        void Reach(Instruction? to, HashSet<object> stored)
        {
            if (to is null) return;
            if (!before.TryGetValue(to, out var known)) before[to] = new(stored);
            else
            {
                var count = known.Count;
                known.IntersectWith(stored);
                if (known.Count == count) return;
            }
            work.Push(to);
        }

        Reach(body.Instructions[0], []);
        while (work.TryPop(out var instruction))
        {
            var stored = before[instruction];
            // A catch or finally block can start after any part of its try block, so it only gets what was stored before the try.
            foreach (var handler in body.ExceptionHandlers.Where(h => h.TryStart == instruction))
            {
                Reach(handler.HandlerStart, stored);
                Reach(handler.FilterStart, stored);
            }

            var after = new HashSet<object>(stored);
            if (instruction.OpCode.Code is Code.Stloc or Code.Ldloca) after.Add(instruction.Operand);
            if (instruction.OpCode.Code is Code.Stfld or Code.Stsfld) after.Add(((Mono.Cecil.FieldReference)instruction.Operand).Name);

            var flow = instruction.OpCode.FlowControl;
            if (instruction.Operand is Instruction target) Reach(target, after);
            if (instruction.Operand is Instruction[] targets)
                foreach (var each in targets) Reach(each, after);
            if (flow is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw)) Reach(instruction.Next, after);
        }
        return before.ToDictionary(pair => pair.Key.Offset, pair => pair.Value);
    }
}
