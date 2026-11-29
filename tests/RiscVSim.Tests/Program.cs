using RiscVSim.Tests;

int pass = 0, fail = 0;
string? filter = args.Length > 0 ? args[0] : null;
foreach (var (name, body) in Tests.All())
{
    if (filter != null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
    try { body(); pass++; Console.WriteLine($"  OK    {name}"); }
    catch (Exception e)
    {
        fail++;
        Console.WriteLine($"  FALHA {name}\n        {(e is TestFailure ? e.Message : e.ToString())}");
    }
}
Console.WriteLine($"\n{pass} passaram, {fail} falharam");
return fail == 0 ? 0 : 1;
