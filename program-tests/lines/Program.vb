Imports System.Collections.Generic
Imports System.Threading.Tasks

Module Program
    Function Twice(number As Integer) As Integer
        Dim doubled = number * 2
        Return doubled
    End Function

    Sub Finish(ByRef count As Integer)
        count += 10
    End Sub

    Iterator Function Odds(limit As Integer) As IEnumerable(Of Integer)
        For odd = 1 To limit Step 2
            Yield odd
        Next
    End Function

    Async Function Later(start As Integer) As Task(Of Integer)
        Dim value = start + 1
        Await Task.Yield()
        value *= 10
        Return value
    End Function

    Sub Main()
        Dim total = 0
        Dim seen As New List(Of Integer)
        For i = 1 To 2
            total += Twice(i)
            seen.Add(i)
        Next
        Finish(total)
        Dim grow As Action = Sub() total += 100
        grow()
        For Each odd In Odds(3)
            total += odd
        Next
        Dim waited = Later(4).Result
        If total > 100 Then
            Console.WriteLine($"{total} {waited}")
        Else
            total = 0
        End If
        Dim tab = vbTab
        Dim path = "C:\maze"
        Dim ready = True
        visits += 1
    End Sub

    Dim visits As Integer = 0
End Module
