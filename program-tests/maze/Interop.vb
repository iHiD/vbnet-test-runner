Imports System.IO

Public NotInheritable Class Interop
    Private Shared ReadOnly Calls As New StreamWriter(Environment.GetEnvironmentVariable("INTEROP_CALLS")) With {.AutoFlush = True}
    Private Shared ReadOnly Replies As New StreamReader(Environment.GetEnvironmentVariable("INTEROP_REPLIES"))

    Shared Sub New()
        Exec("program_started", 0)
    End Sub

    Public Shared Function Exec(name As String, line As Integer, ParamArray args As Object()) As String
        Calls.WriteLine(String.Join(vbTab, New Object() {name, line}.Concat(args)))

        Dim reply = If(Replies.ReadLine(), "").Split({vbTab}, 2, StringSplitOptions.None)
        If reply(0) <> "ok" Then Environment.Exit(1)
        Return If(reply.Length > 1, reply(1), "")
    End Function
End Class
