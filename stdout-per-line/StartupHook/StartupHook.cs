using System.Diagnostics;
using System.Text;

// bin/run-program.sh names this assembly in DOTNET_STARTUP_HOOKS, so the runtime calls
// Initialize before the program's Main.
internal class StartupHook
{
    public static void Initialize()
    {
        var calls = Environment.GetEnvironmentVariable("INTEROP_CALLS");
        if (string.IsNullOrEmpty(calls)) return;
        try
        {
            var pipe = new FileStream(calls, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            Console.SetOut(new StdoutPerLine.Output(Console.Out, pipe));
        }
        catch (IOException)
        {
            // With no pipe to write to, the program's output is left as it is.
        }
    }
}

namespace StdoutPerLine
{
    // Takes the place of Console.Out. Each write sends one stdout_written event, with all the text
    // it wrote and the line of the student's Program file that made it, and then passes the text
    // on to the program's real output. A write often makes other writes (WriteLine writes the text,
    // then the new line), so the text is collected until the outermost write returns.
    internal sealed class Output(TextWriter output, Stream pipe) : TextWriter
    {
        readonly StringBuilder text = new();
        int depth;

        public override Encoding Encoding => output.Encoding;

        void Whole(Action write)
        {
            depth++;
            try
            {
                write();
            }
            finally
            {
                depth--;
            }
            if (depth == 0) Send();
        }

        void Send()
        {
            if (text.Length == 0) return;
            var written = text.ToString();
            text.Clear();
            output.Write(written);
            output.Flush();
            var line = Line();
            var bytes = Encoding.UTF8.GetBytes($"@stdout_written\t{(line > 0 ? line : "")}\t{Escape(written)}\n");
            try
            {
                pipe.Write(bytes);
                pipe.Flush();
            }
            catch (IOException)
            {
                // The caller has stopped reading, so the event has nowhere to go.
            }
        }

        // The innermost frame in the student's file, which is Program.cs, Program.fs or Program.vb.
        static int Line()
        {
            foreach (var frame in new StackTrace(2, true).GetFrames())
            {
                var file = frame.GetFileName();
                if (file != null && Path.GetFileNameWithoutExtension(file) == "Program" && frame.GetFileLineNumber() > 0)
                    return frame.GetFileLineNumber();
            }
            return 0;
        }

        static string Escape(string field) =>
            field.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");

        public override void Flush() => Whole(() => { });
        public override void Write(char value) => Whole(() => text.Append(value));
        public override void Write(char[] buffer, int index, int count) => Whole(() => text.Append(buffer, index, count));
        public override void Write(ReadOnlySpan<char> buffer)
        {
            depth++;
            try
            {
                text.Append(buffer);
            }
            finally
            {
                depth--;
            }
            if (depth == 0) Send();
        }
        public override void Write(string? value) => Whole(() => text.Append(value));
        public override void Write(char[]? buffer) => Whole(() => text.Append(buffer));
        public override void Write(bool value) => Whole(() => base.Write(value));
        public override void Write(int value) => Whole(() => base.Write(value));
        public override void Write(uint value) => Whole(() => base.Write(value));
        public override void Write(long value) => Whole(() => base.Write(value));
        public override void Write(ulong value) => Whole(() => base.Write(value));
        public override void Write(float value) => Whole(() => base.Write(value));
        public override void Write(double value) => Whole(() => base.Write(value));
        public override void Write(decimal value) => Whole(() => base.Write(value));
        public override void Write(object? value) => Whole(() => base.Write(value));
        public override void Write(StringBuilder? value) => Whole(() => base.Write(value));
        public override void Write(string format, object? arg0) => Whole(() => base.Write(format, arg0));
        public override void Write(string format, object? arg0, object? arg1) => Whole(() => base.Write(format, arg0, arg1));
        public override void Write(string format, object? arg0, object? arg1, object? arg2) => Whole(() => base.Write(format, arg0, arg1, arg2));
        public override void Write(string format, params object?[] arg) => Whole(() => base.Write(format, arg));
        public override void WriteLine() => Whole(() => text.Append(CoreNewLine));
        public override void WriteLine(char value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(char[]? buffer) => Whole(() => base.WriteLine(buffer));
        public override void WriteLine(char[] buffer, int index, int count) => Whole(() => base.WriteLine(buffer, index, count));
        public override void WriteLine(ReadOnlySpan<char> buffer)
        {
            depth++;
            try
            {
                text.Append(buffer).Append(CoreNewLine);
            }
            finally
            {
                depth--;
            }
            if (depth == 0) Send();
        }
        public override void WriteLine(string? value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(bool value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(int value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(uint value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(long value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(ulong value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(float value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(double value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(decimal value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(object? value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(StringBuilder? value) => Whole(() => base.WriteLine(value));
        public override void WriteLine(string format, object? arg0) => Whole(() => base.WriteLine(format, arg0));
        public override void WriteLine(string format, object? arg0, object? arg1) => Whole(() => base.WriteLine(format, arg0, arg1));
        public override void WriteLine(string format, object? arg0, object? arg1, object? arg2) => Whole(() => base.WriteLine(format, arg0, arg1, arg2));
        public override void WriteLine(string format, params object?[] arg) => Whole(() => base.WriteLine(format, arg));
    }
}
