# Output (`programs.stdout_per_line`)

For each write to `Console.Out`, the program sends a `stdout_written` event.
Its fields are the line of `Program.vb` that printed it and the text.
The line is empty when the write didn't come from `Program.vb`.
The caller then knows which calls each piece of output came between.
The text still goes to the program's output.

```
move	3
@stdout_written	4	moved\n
```

`bin/run-program.sh` names `stdout-per-line/StdoutPerLine.dll` in `DOTNET_STARTUP_HOOKS`, so the runtime runs it before the program's `Main`.
The image builds it from the runner's `stdout-per-line/StartupHook/` folder.
The hook replaces `Console.Out` with a writer that sends each write as one event.
It takes the line from the innermost frame of `Program.vb` in a `StackTrace`, which reads the debug symbols that the build leaves beside the program.

- Each `Console.Write` and `Console.WriteLine` sends one event, with all the text the call wrote.
- A tab, a new line, a carriage return and a backslash in the text are escaped, so one print is always one line on the pipe.
- Output written to `Console.Error` sends no event.
