using System.Globalization;

namespace SMG.BlazorComponents;

/// <summary>Built-in component texts, picked from the current UI culture (Turkish or English).</summary>
public static class SmgTexts
{
    private static string Pick(string tr, string en) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? tr : en;

    public static string Ok => Pick("Tamam", "OK");
    public static string Cancel => Pick("Vazgeç", "Cancel");
    public static string Close => Pick("Kapat", "Close");
    public static string Search => Pick("Ara", "Search");
    public static string Select => Pick("Seç", "Select");
    public static string SelectAll => Pick("Tümünü seç", "Select all");
    public static string SelectRow => Pick("Satırı seç", "Select row");
    public static string NoOptions => Pick("Seçenek yok", "No options");
    public static string NoResults => Pick("Sonuç yok", "No results");
    public static string NoRecords => Pick("Kayıt yok", "No records");
    public static string PageSize => Pick("Sayfa boyutu", "Rows per page");
    public static string FirstPage => Pick("İlk sayfa", "First page");
    public static string PreviousPage => Pick("Önceki sayfa", "Previous page");
    public static string NextPage => Pick("Sonraki sayfa", "Next page");
    public static string LastPage => Pick("Son sayfa", "Last page");
    public static string TogglePassword => Pick("Şifreyi göster/gizle", "Show/hide password");
    public static string DropFile => Pick("Dosyayı buraya bırak ya da seç", "Drop the file here or choose it");
    public static string ReplaceFile => Pick("Değiştirmek için başka bir dosya bırak ya da seç", "Drop or choose another file to replace it");
    public static string Selected(int count) => Pick($"{count} seçili", $"{count} selected");
}
