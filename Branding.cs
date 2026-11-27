namespace DynamicIsland;

/// Имя программы в одном месте (раньше — «Dynamic Island»; это торговая марка Apple, поэтому для публикации — Islet): заголовки окон, трей, уведомления.
/// Внутренние вещи (папка настроек %AppData%\DynamicIsland, имя сборки, ключ автозапуска)
/// намеренно остались прежними — иначе потерялись бы настройки и сломался бы запуск.
public static class Branding
{
    public const string Name = "Islet";
    public const string Version = "1.0.1";
    /// Страница проекта на GitHub — сюда ведут «Проверить обновления» и ссылка в справке.
    public const string RepoUrl = "https://github.com/comfypavl6621-art/islet";
    /// Ссылка на донат (PayPal.Me, Ko-fi, Boosty…). Пусто — кнопка «Поддержать автора» скрыта.
    public const string DonateUrl = "";

    /// Значок программы из ресурсов (для окон и трея).
    public static System.Windows.Media.ImageSource? WindowIcon
    {
        get
        {
            try { return System.Windows.Media.Imaging.BitmapFrame.Create(new System.Uri("pack://application:,,,/icon.ico")); }
            catch { return null; }
        }
    }
}
