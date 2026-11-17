using System.ComponentModel;

namespace StarvingDisk.Services;

internal static class FileActionErrors
{
    internal static string Describe(Exception failure)
    {
        for (Exception? error = failure; error is not null; error = error.InnerException)
        {
            // Managed I/O errors and Shell errors can carry HRESULT_FROM_WIN32 rather than a native code.
            var result = (uint)error.HResult;
            var code = error is Win32Exception native ? (uint)native.NativeErrorCode
                : result >> 16 == 0x8007 ? result & 0xffff : result;
            // The Shell also returns COPYENGINE_E_* HRESULTs defined in the Windows SDK (sherrors.h).
            var detail = code switch
            {
                5 or 0x80270021 or 0x80270022 => "Windows denegó el acceso. Comprueba los permisos del archivo y de la carpeta que quieres modificar.",
                19 => "La unidad tiene protección contra escritura. Comprueba la configuración o el interruptor del dispositivo.",
                0x8027003f => "Windows indicó que el archivo es de solo lectura.",
                15 or 20 or 21 or 1167 => "La unidad no está disponible. Comprueba su conexión y vuelve a analizar.",
                32 or 33 or 0x80270027 or 0x80270028 => "El archivo está en uso. Ciérralo en la aplicación que lo usa y vuelve a intentarlo.",
                39 or 112 or 0x80270032 or 0x80270033 => "La unidad se quedó sin espacio para completar el cambio.",
                _ => null
            };
            if (detail is not null) return $"{detail} (Windows {(code > 0xffff ? $"0x{code:X8}" : code.ToString())}) {failure.Message}";
        }
        return failure.Message;
    }
}
