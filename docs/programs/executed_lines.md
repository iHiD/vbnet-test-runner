# Program runs: `executed_lines`

When `bin/run-program.sh` runs a program built by `bin/build-program.sh`, the caller is told each line of `Program.vb` as it runs.
A caller can use the lines to play the run back one line at a time.

## The events

An event is one line on the calls pipe, made of fields separated by tabs.
The first field is `@` and the event's name.
An event gets no reply.
Calls and events share one pipe, so the caller reads them in the order they happened.

| Event | Fields | When |
|---|---|---|
| `@line_started` | The line | Before each line of `Program.vb` runs |
| `@variable_changed` | The line that made the change, the variable's name, its value | Once for each local variable or parameter that a line changed |
| `@lines_stopped` | The line | After 10,000 `@line_started` events |

- Inside a field, a tab is written `\t`, a new line `\n`, a carriage return `\r` and a backslash `\\`.
- The changes a line made are sent before the next `@line_started` of the same method call, or before the method returns.
- If a line calls a method and then sets a variable from the result, the change arrives after the called method's lines, and it names the calling line.
- A method's parameters are sent as changes on the method's first line, straight after its `@line_started`.
- No event carries a depth.
- Each value is text, cut at 100 characters, and written as Visual Basic would write it.
  A list shows as `{1, 2}`, a dictionary as `{{"a", 1}}`, a Boolean as `True`, an empty reference as `Nothing`, and an object of one of the student's own classes as `Robot With {.Position = 3}`.
- After `@lines_stopped` the program carries on with no more line or variable events, and its calls still reach the caller.

For example, this program:

```vb
Module Program
    Sub Main()
        Dim steps = 0
        For i = 1 To 2
            Move()
            steps += 1
        Next
    End Sub
End Module
```

sends these lines:

```
@line_started	3
@variable_changed	3	steps	0
@line_started	4
@variable_changed	4	i	1
@line_started	5
program_started	0
move	5
@line_started	6
@variable_changed	6	steps	1
@line_started	4
@variable_changed	4	i	2
@line_started	5
move	5
@line_started	6
@variable_changed	6	steps	2
@line_started	4
```

## Which lines are reported

Visual Basic's debug information marks more lines than C#'s does.

- The line that starts a `Sub` or `Function`, and each line that ends a block (`End Sub`, `End If`, `End While`, a bare `Loop`, `Else`, `Case Else`, `Do`, `Try` and `Finally`), report no line.
  Variables are still read there, so a change made by the line before is still sent.
- `Next` moves a loop on to its next turn, so it reports the line of its `For` or `For Each` again, as C# reports a `for` line on each turn.
- `Loop While` and `Loop Until` test a condition, so they are reported.

## How it works

.NET has no hook that calls you on every line.
A compiled program comes with debug information, which marks the instruction where each statement begins and names the local variables.

1. `bin/build-program.sh` adds `line-trace/LineTrace.targets` to the build of the program.
2. Straight after the compiler runs, that file runs the rewriter (`src/LineTrace/Rewriter`).
   The rewriter opens the compiled assembly and its debug information with the Mono.Cecil library.
   In every method that comes from `Program.vb` it inserts a call at the start of the method, calls at each mark, and calls before each return.
3. The runtime library (`src/LineTrace/Runtime`) receives those calls while the program runs.
   It keeps a frame for each method call, works out which variables changed and which line changed them, and writes the events to the pipe named in `INTEROP_CALLS`.

The rewriter and the runtime library are a copy of the C# test runner's (https://github.com/iHiD/csharp-test-runner, branch `executed_lines`), changed for the names the Visual Basic compiler uses:

- A `Function` keeps its result in a hidden variable with the function's own name, which is left out.
- A variable used in a lambda moves into a field such as `$VB$Local_total` of a class such as `_Closure$__4-0`, and is reported as `total`.
- An iterator or an `Async Function` keeps its variables in fields such as `$VB$ResumableLocal_total$0` of a class such as `VB$StateMachine_2_Odds`.

## What it leaves out

- Only `Program.vb` is traced.
  Other files run untraced.
- A field is not a local variable, so a method that changes a field of its own object, or a `Module`'s own variable, shows no change on that line.
  The change shows on the caller's line if the caller holds the object in a variable.
- A `Shared` constructor is not traced, and neither is the line that sets a `Module`'s own variable.
  .NET runs that code when the program first uses the variable, so its line would appear in the middle of another line.
- A variable that a lambda shares with the method around it is reported twice when the lambda changes it: on the lambda's line, and on the line that called the lambda.
- Several statements on one line make one event.
  A statement that covers several lines reports its first line.
- In an iterator or an `Async Function`, a change made by the last line before the method returns or pauses is dropped.
- `Next j, i` ends two loops, and reports the line of the inner loop's `For`, so a change to `i` there names that line.
- A variable with a name that starts with `_` is left out.
- A lazy sequence shows as `<sequence>`, because listing it would run the student's code a second time.
- Events from two threads would mix.
  This has not been tried.
- A traced line costs a few microseconds, and a tight loop stays slower than an untraced one after the events stop.
