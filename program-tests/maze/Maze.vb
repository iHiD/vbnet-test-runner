Imports System.Runtime.CompilerServices

Public Module Maze
    Public Sub Move(<CallerLineNumber> Optional line As Integer = 0)
        Interop.Exec("move", line)
    End Sub

    Public Sub TurnLeft(<CallerLineNumber> Optional line As Integer = 0)
        Interop.Exec("turn_left", line)
    End Sub
End Module
