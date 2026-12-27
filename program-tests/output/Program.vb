Module Program
    Sub StepOnce()
        Move()
        Console.WriteLine("moved")
    End Sub

    Sub Main()
        Console.WriteLine("Starting")
        StepOnce()
        Console.Write("a" & vbTab) : Console.WriteLine("b\c")
        Console.Write("{0} moves", 3)
    End Sub
End Module
