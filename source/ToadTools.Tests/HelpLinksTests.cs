using ToadTools.Connection;

namespace ToadTools.Tests;

public class HelpLinksTests
{
    [Test]
    public async Task Page_LeadsToToadSystemsCommandPage() =>
        await Assert.That(HelpLinks.Page("ParamChecker")).IsEqualTo("https://toadsystems.ru/toadtools/paramchecker");

    [Test]
    public async Task Catalog_LeadsToToadSystemsCatalog() =>
        await Assert.That(HelpLinks.Catalog).IsEqualTo("https://toadsystems.ru/toadtools");
}
