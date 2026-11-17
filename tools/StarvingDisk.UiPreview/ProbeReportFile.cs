internal static class ProbeReportFile
{
    // Test artifacts are immutable per run. Only a GUID is accepted, never an output path.
    internal static string NewName(string prefix, string[] args)
    {
        if (args.Length is < 1 or > 2) throw new ArgumentException("La prueba solo admite un identificador de ejecución opcional.");
        var id = Guid.NewGuid();
        if (args.Length == 2 && !Guid.TryParseExact(args[1], "N", out id)) throw new ArgumentException("Identificador de prueba inválido.");
        return prefix + "-" + id.ToString("N") + ".json";
    }
}
