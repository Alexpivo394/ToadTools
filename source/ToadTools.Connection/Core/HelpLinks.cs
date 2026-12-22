namespace ToadTools.Connection;

/// <summary>Справка ToadTools на сайте ToadSystems: страница команды — <c>/toadtools/&lt;страница вики в нижнем регистре&gt;</c>.</summary>
public static class HelpLinks
{
    /// <summary>Каталог команд ToadTools.</summary>
    public const string Catalog = "https://toadsystems.ru/toadtools";

    /// <summary>Страница команды по имени страницы вики (ParamChecker → /toadtools/paramchecker).</summary>
    public static string Page(string wikiPage) => $"{Catalog}/{wikiPage.ToLowerInvariant()}";
}
