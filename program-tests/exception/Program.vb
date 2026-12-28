Module Program
    Function First(steps As Integer()) As Integer
        Return steps(3)
    End Function

    Function Count(steps As Integer()) As Integer
        Return First(steps) + 1
    End Function

    Sub Main()
        Move()
        Console.WriteLine(Count({1, 2}))
    End Sub
End Module
