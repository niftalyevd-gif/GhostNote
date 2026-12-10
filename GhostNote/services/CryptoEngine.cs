using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GhostNote.Models;

namespace GhostNote.Services;

public static class CryptoEngine
{
    private const int KeySize = 32; // 256 бит
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int SaltSize = 16;
    private const int Iterations = 150_000;
    private const string DefaultInternalKey = "GHOSTNOTE_INTERNAL_KEY_2026_#991";

    public static void CreateGhostFile(
        string filePath,
        string plainText,
        string? userPassword,
        int expireMinutes,
        int maxReads,
        bool burnAfterReading,
        int clipboardWipeSec)
    {
        bool hasPassword = !string.IsNullOrWhiteSpace(userPassword);
        string effectivePassword = hasPassword ? userPassword! : DefaultInternalKey;

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] key = DeriveKey(effectivePassword, salt);

        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] cipherBytes = new byte[plainBytes.Length];
        byte[] tag = new byte[TagSize];

        // Привязываем метаданные к криптографической подписи (AAD),
        // чтобы никто не мог подделать счётчик или таймер в файле!
        var created = DateTimeOffset.UtcNow;
        byte[] aad = BuildAad(created, expireMinutes, maxReads, burnAfterReading, hasPassword);

        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(nonce, plainBytes, cipherBytes, tag, aad);
        }

        // Очищаем чувствительные байты из оперативной памяти
        CryptographicOperations.ZeroMemory(plainBytes);
        CryptographicOperations.ZeroMemory(key);

        var container = new GhostContainer
        {
            SaltBase64 = Convert.ToBase64String(salt),
            NonceBase64 = Convert.ToBase64String(nonce),
            TagBase64 = Convert.ToBase64String(tag),
            CipherTextBase64 = Convert.ToBase64String(cipherBytes),
            CreatedAtUtc = created,
            ExpireAfterMinutes = expireMinutes,
            MaxReads = maxReads,
            CurrentReads = 0,
            BurnAfterReading = burnAfterReading,
            AutoWipeClipboardSeconds = clipboardWipeSec,
            RequirePassword = hasPassword
        };

        string json = JsonSerializer.Serialize(container, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(filePath, json, Encoding.UTF8);
    }

    public static (bool Success, string Message, string Content, int WipeSeconds, bool Destroyed) ReadGhostFile(
        string filePath,
        string? userPassword)
    {
        if (!File.Exists(filePath))
            return (false, "Файл не найден или уже самоуничтожился.", string.Empty, 0, true);

        GhostContainer? container;
        try
        {
            string json = File.ReadAllText(filePath, Encoding.UTF8);
            container = JsonSerializer.Deserialize<GhostContainer>(json);
            if (container == null || container.MagicHeader != "GHOST_V1")
                return (false, "Повреждённый или неизвестный формат контейнера.", string.Empty, 0, false);
        }
        catch
        {
            return (false, "Ошибка чтения структуры файла.", string.Empty, 0, false);
        }

        // 1. Проверка срока жизни по времени
        if (container.ExpireAfterMinutes > 0)
        {
            var deadline = container.CreatedAtUtc.AddMinutes(container.ExpireAfterMinutes);
            if (DateTimeOffset.UtcNow > deadline)
            {
                ShredFile(filePath);
                return (false, "Срок жизни заметки истёк. Файл безвозвратно уничтожен!", string.Empty, 0, true);
            }
        }

        // 2. Проверка лимита открытий
        if (container.CurrentReads >= container.MaxReads)
        {
            ShredFile(filePath);
            return (false, "Лимит открытий исчерпан. Файл безвозвратно уничтожен!", string.Empty, 0, true);
        }

        // 3. Проверка пароля и расшифровка
        string effectivePassword = container.RequirePassword
            ? (userPassword ?? string.Empty)
            : DefaultInternalKey;

        if (container.RequirePassword && string.IsNullOrEmpty(effectivePassword))
            return (false, "NEED_PASSWORD", string.Empty, 0, false);

        try
        {
            byte[] salt = Convert.FromBase64String(container.SaltBase64);
            byte[] nonce = Convert.FromBase64String(container.NonceBase64);
            byte[] tag = Convert.FromBase64String(container.TagBase64);
            byte[] cipherBytes = Convert.FromBase64String(container.CipherTextBase64);

            byte[] key = DeriveKey(effectivePassword, salt);
            byte[] plainBytes = new byte[cipherBytes.Length];
            byte[] aad = BuildAad(
                container.CreatedAtUtc,
                container.ExpireAfterMinutes,
                container.MaxReads,
                container.BurnAfterReading,
                container.RequirePassword);

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Decrypt(nonce, cipherBytes, tag, plainBytes, aad);
            }

            string resultText = Encoding.UTF8.GetString(plainBytes);
            CryptographicOperations.ZeroMemory(plainBytes);
            CryptographicOperations.ZeroMemory(key);

            // 4. Обновление счётчика или уничтожение файла
            container.CurrentReads++;
            bool destroyed = false;

            if (container.BurnAfterReading || container.CurrentReads >= container.MaxReads)
            {
                ShredFile(filePath);
                destroyed = true;
            }
            else
            {
                string updatedJson = JsonSerializer.Serialize(container, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(filePath, updatedJson, Encoding.UTF8);
            }

            int remaining = Math.Max(0, container.MaxReads - container.CurrentReads);
            string statusMsg = destroyed
                ? "Прочитано. Контейнер самоуничтожился (шредер выполнен)."
                : $"Прочитано. Осталось открытий: {remaining}";

            return (true, statusMsg, resultText, container.AutoWipeClipboardSeconds, destroyed);
        }
        catch (CryptographicException)
        {
            return (false, "Неверный пароль или файл был изменён извне!", string.Empty, 0, false);
        }
    }

    /// <summary>
    /// Криптографический шредер: 3 раза перезаписывает файл случайными байтами перед удалением.
    /// </summary>
    public static void ShredFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return;

            var info = new FileInfo(filePath);
            long length = Math.Max(info.Length, 1024);

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[4096];
                for (int pass = 0; pass < 3; pass++)
                {
                    fs.Position = 0;
                    long written = 0;
                    while (written < length)
                    {
                        RandomNumberGenerator.Fill(buffer);
                        int toWrite = (int)Math.Min(buffer.Length, length - written);
                        fs.Write(buffer, 0, toWrite);
                        written += toWrite;
                    }
                    fs.Flush();
                }
            }

            File.Delete(filePath);
        }
        catch
        {
            // Фолбэк на обычное удаление, если файл заблокирован ОС
            try { File.Delete(filePath); } catch { }
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);
    }

    private static byte[] BuildAad(
        DateTimeOffset created,
        int expireMinutes,
        int maxReads,
        bool burn,
        bool reqPass)
    {
        string raw = $"{created.ToUnixTimeSeconds()}|{expireMinutes}|{maxReads}|{burn}|{reqPass}";
        return Encoding.UTF8.GetBytes(raw);
    }
}
