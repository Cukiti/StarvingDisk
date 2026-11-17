using StarvingDisk.Models;

namespace StarvingDisk.Services;

public static class VolumeSpaceText
{
    public const string AttributionNote = "Variación observada; otras aplicaciones también pueden cambiar el espacio libre. No acredita espacio recuperado por StarvingDisk.";
    public static string Describe(VolumeSpaceObservation observation)
    {
        var root = observation.Before.RootPath;
        if (observation.FreeSpaceDelta is not { } delta)
            return $"{root}: medición no comparable o no disponible; no se calcula espacio recuperado.";
        var before = ClassificationService.FormatBytes(observation.Before.FreeBytes!.Value);
        var after = ClassificationService.FormatBytes(observation.After.FreeBytes!.Value);
        var change = delta == 0 ? "sin variación observable" :
            $"{ClassificationService.FormatBytes(Math.Abs(delta))} {(delta > 0 ? "más" : "menos")} libres";
        return $"{root}: {before} → {after} libres · {change}.";
    }
}
