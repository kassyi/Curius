namespace OperatorMacroSiteCases;

public static class Sites
{
    public static void StatementAssignment(int a, int b)
    {
        int c;
        c = a + b;
    }

    public static void ChainedAssignment(int a, int b)
    {
        int c;
        int d;
        c = d = a + b;
    }

    public static void DeclarationWithInitializer(int a, int b)
    {
        int c = a + b;
    }

    public static void DeclarationWithoutInitializer()
    {
        int c;
    }

    public static void ForInitializer(int a)
    {
        for (int i = a + 1; i < 10; i++)
        {
        }
    }

    public static void UsingDeclaration(System.IDisposable resource)
    {
        using var held = resource;
    }
}
