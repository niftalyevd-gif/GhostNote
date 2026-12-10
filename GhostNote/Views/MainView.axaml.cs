using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GhostNote.Services;

namespace GhostNote.Views;

public partial class MainView : UserControl
{
    private readonly DispatcherTimer _clipboardTimer;
    private int _clipboardSecondsLeft;
    private IStorageFile? _selectedGhostFile;

    private TextBlock _charCountText = null!;
    private TextBox _secretInputBox = null!;
    private TextBlock _expireLabel = null!;
    private Slider _expireSlider = null!;
    private TextBlock _readsLabel = null!;
    private Slider _readsSlider = null!;
    private TextBlock _clipboardLabel = null!;
    private Slider _clipboardSlider = null!;
    private ToggleSwitch _burnToggle = null!;
    private TextBlock _passwordStrengthText = null!;
    private TextBox _createPasswordBox = null!;
    private Button _genPasswordBtn = null!;
    private ProgressBar _passwordStrengthBar = null!;
    private Button _saveGhostBtn = null!;
    private TextBox _selectedFileBox = null!;
    private Button _browseFileBtn = null!;
    private TextBox _openPasswordBox = null!;
    private Button _decryptBtn = null!;
    private Border _decryptedCard = null!;
    private TextBlock _clipboardCountdownText = null!;
    private TextBox _decryptedOutputBox = null!;
    private Button _copySafeBtn = null!;
    private Button _hideOutputBtn = null!;
    private Button _shredAnyFileBtn = null!;
    private TextBlock _statusText = null!;

    public MainView()
    {
        AvaloniaXamlLoader.Load(this);
        BindControls();

        _clipboardTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clipboardTimer.Tick += ClipboardTimer_Tick;

        WireEvents();
    }
    private void BindControls()
    {
        _charCountText = this.FindControl<TextBlock>("CharCountText")!;
        _secretInputBox = this.FindControl<TextBox>("SecretInputBox")!;
        _expireLabel = this.FindControl<TextBlock>("ExpireLabel")!;
        _expireSlider = this.FindControl<Slider>("ExpireSlider")!;
        _readsLabel = this.FindControl<TextBlock>("ReadsLabel")!;
        _readsSlider = this.FindControl<Slider>("ReadsSlider")!;
        _clipboardLabel = this.FindControl<TextBlock>("ClipboardLabel")!;
        _clipboardSlider = this.FindControl<Slider>("ClipboardSlider")!;
        _burnToggle = this.FindControl<ToggleSwitch>("BurnToggle")!;
        _passwordStrengthText = this.FindControl<TextBlock>("PasswordStrengthText")!;
        _createPasswordBox = this.FindControl<TextBox>("CreatePasswordBox")!;
        _genPasswordBtn = this.FindControl<Button>("GenPasswordBtn")!;
        _passwordStrengthBar = this.FindControl<ProgressBar>("PasswordStrengthBar")!;
        _saveGhostBtn = this.FindControl<Button>("SaveGhostBtn")!;
        _selectedFileBox = this.FindControl<TextBox>("SelectedFileBox")!;
        _browseFileBtn = this.FindControl<Button>("BrowseFileBtn")!;
        _openPasswordBox = this.FindControl<TextBox>("OpenPasswordBox")!;
        _decryptBtn = this.FindControl<Button>("DecryptBtn")!;
        _decryptedCard = this.FindControl<Border>("DecryptedCard")!;
        _clipboardCountdownText = this.FindControl<TextBlock>("ClipboardCountdownText")!;
        _decryptedOutputBox = this.FindControl<TextBox>("DecryptedOutputBox")!;
        _copySafeBtn = this.FindControl<Button>("CopySafeBtn")!;
        _hideOutputBtn = this.FindControl<Button>("HideOutputBtn")!;
        _shredAnyFileBtn = this.FindControl<Button>("ShredAnyFileBtn")!;
        _statusText = this.FindControl<TextBlock>("StatusText")!;
    }

    private void WireEvents()
    {
        _secretInputBox.TextChanged += (_, _) =>
        {
            int len = _secretInputBox.Text?.Length ?? 0;
            _charCountText.Text = $"{len} симв.";
        };

        _expireSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != nameof(Slider.Value)) return;
            int mins = (int)_expireSlider.Value;
            if (mins == 0) _expireLabel.Text = "Без таймера";
            else if (mins < 60) _expireLabel.Text = $"{mins} мин.";
            else _expireLabel.Text = $"{mins / 60} ч. {mins % 60} мин.";
        };

        _readsSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != nameof(Slider.Value)) return;
            int count = (int)_readsSlider.Value;
            _readsLabel.Text = count == 1 ? "1 раз" : $"{count} раз(а)";
        };

        _clipboardSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != nameof(Slider.Value)) return;
            int sec = (int)_clipboardSlider.Value;
            _clipboardLabel.Text = sec == 0 ? "Не очищать" : $"{sec} сек.";
        };

        _createPasswordBox.TextChanged += (_, _) => UpdatePasswordStrength(_createPasswordBox.Text ?? string.Empty);

        _genPasswordBtn.Click += (_, _) =>
        {
            _createPasswordBox.Text = GenerateStrongPassword(18);
            SetStatus("Сгенерирован криптостойкий 18-символьный ключ.", "#58A6FF");
        };

        _saveGhostBtn.Click += SaveGhostBtn_Click;
        _browseFileBtn.Click += BrowseFileBtn_Click;
        _decryptBtn.Click += DecryptBtn_Click;
        _copySafeBtn.Click += CopySafeBtn_Click;
        _hideOutputBtn.Click += HideOutputBtn_Click;
        _shredAnyFileBtn.Click += ShredAnyFileBtn_Click;
    }
    private async void SaveGhostBtn_Click(object? sender, RoutedEventArgs e)
    {
        string text = _secretInputBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetStatus("Введите текст заметки перед сохранением.", "#F85149");
            return;
        }

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить самоуничтожающийся файл",
            SuggestedFileName = $"secret_{DateTime.Now:yyyyMMdd_HHmm}.ghost",
            DefaultExtension = "ghost",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("GhostNote Container") { Patterns = new[] { "*.ghost" } }
            }
        });

        if (file == null) return;

        try
        {
            string? localPath = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(localPath))
            {
                SetStatus("Не удалось получить локальный путь для записи.", "#F85149");
                return;
            }

            CryptoEngine.CreateGhostFile(
                localPath,
                text,
                _createPasswordBox.Text,
                (int)_expireSlider.Value,
                (int)_readsSlider.Value,
                _burnToggle.IsChecked ?? true,
                (int)_clipboardSlider.Value);

            _secretInputBox.Text = string.Empty;
            _createPasswordBox.Text = string.Empty;
            SetStatus($"Контейнер создан и зашифрован: {Path.GetFileName(localPath)}", "#3FB950");
        }
        catch (Exception ex)
        {
            SetStatus($"Ошибка шифрования: {ex.Message}", "#F85149");
        }
    }

    private async void BrowseFileBtn_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите .ghost файл",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("GhostNote Container") { Patterns = new[] { "*.ghost" } },
                FilePickerFileTypes.All
            }
        });

        if (files.Count > 0)
        {
            _selectedGhostFile = files[0];
            _selectedFileBox.Text = _selectedGhostFile.Name;
            _decryptedCard.IsVisible = false;
            _decryptedOutputBox.Text = string.Empty;
            SetStatus($"Выбран файл: {_selectedGhostFile.Name}", "#8B949E");
        }
    }

    private void DecryptBtn_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedGhostFile == null)
        {
            SetStatus("Сначала выберите файл .ghost.", "#F85149");
            return;
        }

        string? localPath = _selectedGhostFile.TryGetLocalPath();
        if (string.IsNullOrEmpty(localPath))
        {
            SetStatus("Файл недоступен по локальному пути.", "#F85149");
            return;
        }

        var result = CryptoEngine.ReadGhostFile(localPath, _openPasswordBox.Text);

        if (!result.Success)
        {
            if (result.Message == "NEED_PASSWORD")
                SetStatus("Этот контейнер защищён паролем. Введите пароль выше.", "#D29922");
            else
                SetStatus(result.Message, "#F85149");

            if (result.Destroyed)
            {
                _selectedFileBox.Text = string.Empty;
                _selectedGhostFile = null;
            }
            return;
        }

        _decryptedOutputBox.Text = result.Content;
        _decryptedCard.IsVisible = true;
        _openPasswordBox.Text = string.Empty;

        if (result.Destroyed)
        {
            _selectedFileBox.Text = string.Empty;
            _selectedGhostFile = null;
        }

        SetStatus(result.Message, result.Destroyed ? "#D29922" : "#3FB950");

        if (result.WipeSeconds > 0)
        {
            _clipboardSecondsLeft = result.WipeSeconds;
            _clipboardCountdownText.Text = $"Авто-скрытие через {_clipboardSecondsLeft}с";
            _clipboardTimer.Start();
        }
    }
    private async void CopySafeBtn_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard == null || string.IsNullOrEmpty(_decryptedOutputBox.Text)) return;

        await topLevel.Clipboard.SetTextAsync(_decryptedOutputBox.Text);
        int wipeSec = (int)_clipboardSlider.Value > 0 ? (int)_clipboardSlider.Value : 15;
        _clipboardSecondsLeft = wipeSec;
        _clipboardCountdownText.Text = $"Очистка буфера через {_clipboardSecondsLeft}с";
        _clipboardTimer.Start();
        SetStatus($"Скопировано. Буфер обмена будет очищен через {wipeSec} сек.", "#58A6FF");
    }

    private async void HideOutputBtn_Click(object? sender, RoutedEventArgs e)
    {
        _clipboardTimer.Stop();
        _decryptedOutputBox.Text = string.Empty;
        _decryptedCard.IsVisible = false;
        _clipboardCountdownText.Text = string.Empty;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard != null)
            await topLevel.Clipboard.SetTextAsync(string.Empty);

        SetStatus("Экран и буфер обмена принудительно очищены.", "#8B949E");
    }

    private async void ClipboardTimer_Tick(object? sender, EventArgs e)
    {
        _clipboardSecondsLeft--;
        if (_clipboardSecondsLeft > 0)
        {
            _clipboardCountdownText.Text = $"Очистка через {_clipboardSecondsLeft}с";
            return;
        }

        _clipboardTimer.Stop();
        _decryptedOutputBox.Text = string.Empty;
        _decryptedCard.IsVisible = false;
        _clipboardCountdownText.Text = string.Empty;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard != null)
            await topLevel.Clipboard.SetTextAsync(string.Empty);

        SetStatus("Время истекло: текст и буфер обмена автоматически затёрты.", "#D29922");
    }

    private async void ShredAnyFileBtn_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите файл для безвозвратного уничтожения",
            AllowMultiple = false
        });

        if (files.Count == 0) return;

        string? localPath = files[0].TryGetLocalPath();
        if (!string.IsNullOrEmpty(localPath))
        {
            CryptoEngine.ShredFile(localPath);
            SetStatus($"Файл {files[0].Name} перезаписан случайными байтами и уничтожен.", "#3FB950");
        }
    }

    private void UpdatePasswordStrength(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            _passwordStrengthBar.Value = 0;
            _passwordStrengthText.Text = "Без пароля (базовое шифрование)";
            _passwordStrengthText.Foreground = Brush.Parse("#8B949E");
            return;
        }

        int score = Math.Min(100, password.Length * 6);
        if (password.Any(char.IsUpper)) score += 10;
        if (password.Any(char.IsDigit)) score += 10;
        if (password.Any(ch => !char.IsLetterOrDigit(ch))) score += 15;
        score = Math.Min(100, score);

        _passwordStrengthBar.Value = score;
        if (score < 40)
        {
            _passwordStrengthText.Text = "Слабый пароль";
            _passwordStrengthText.Foreground = Brush.Parse("#F85149");
        }
        else if (score < 75)
        {
            _passwordStrengthText.Text = "Средний пароль";
            _passwordStrengthText.Foreground = Brush.Parse("#D29922");
        }
        else
        {
            _passwordStrengthText.Text = "Надёжный пароль";
            _passwordStrengthText.Foreground = Brush.Parse("#3FB950");
        }
    }

    private static string GenerateStrongPassword(int length)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_+=";
        return new string(Enumerable.Range(0, length)
            .Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)])
            .ToArray());
    }

    private void SetStatus(string text, string hexColor)
    {
        _statusText.Text = text;
        _statusText.Foreground = Brush.Parse(hexColor);
    }
}
