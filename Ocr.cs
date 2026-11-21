using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace DynamicIsland;

/// Распознавание текста встроенным в Windows механизмом (локально). Нужен языковой пакет с распознаванием текста.
public static class Ocr
{
    public static async Task<string> RecognizeAsync(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png); ms.Position = 0;
        using var ras = ms.AsRandomAccessStream();
        var dec = await BitmapDecoder.CreateAsync(ras);
        using var sb = await dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var eng = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new Exception("Нет языка распознавания текста. Установите его: Параметры → Время и язык → Язык и регион → ваш язык → Параметры языка.");
        return (await eng.RecognizeAsync(sb)).Text;
    }
}
