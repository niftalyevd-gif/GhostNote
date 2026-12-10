using System;

namespace GhostNote.Models;

public class GhostContainer
{
    public string MagicHeader { get; set; } = "GHOST_V1";
    public string SaltBase64 { get; set; } = string.Empty;
    public string NonceBase64 { get; set; } = string.Empty;
    public string TagBase64 { get; set; } = string.Empty;
    public string CipherTextBase64 { get; set; } = string.Empty;

    // Параметры самоуничтожения
    public DateTimeOffset CreatedAtUtc { get; set; }
    public int ExpireAfterMinutes { get; set; } // 0 = без таймера
    public int MaxReads { get; set; }           // Сколько раз можно открыть (1..10)
    public int CurrentReads { get; set; }       // Текущий счётчик открытий
    public bool BurnAfterReading { get; set; }  // Физическое затирание файла после чтения
    public int AutoWipeClipboardSeconds { get; set; } // Очистка буфера обмена
    public bool RequirePassword { get; set; }
}
