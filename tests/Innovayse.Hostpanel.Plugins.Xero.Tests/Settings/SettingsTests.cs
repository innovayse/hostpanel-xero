using Innovayse.Hostpanel.Plugins.Xero.Settings;
using Microsoft.Extensions.Configuration;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Settings;

/// <summary>The settings and the account map.</summary>
public sealed class SettingsTests
{
    /// <summary>A valid key of 32 bytes.</summary>
    private const string TokenKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    /// <summary>A map with comments, blank lines and two currencies parses.</summary>
    [Fact]
    public void AccountMap_ParsesEveryCurrency()
    {
        var map = AccountMapParser.Parse("# panel currencies\nUSD sales=200 bank=090\n\nNZD bank=091 sales=SALES\r\n");

        map.Count.Should().Be(2);
        map.Find("usd").Should().Be(new CurrencyAccounts("USD", "200", "090"));
        map.Find("NZD")!.BankAccountCode.Should().Be("091");
        map.Find("EUR").Should().BeNull();
    }

    /// <summary>An invalid line is refused with its number only.</summary>
    /// <param name="text">The setting text.</param>
    [Theory]
    [InlineData("usd sales=200 bank=090")]
    [InlineData("USD sales=200")]
    [InlineData("USD sales=200 bank=090 extra=1")]
    [InlineData("USD sales=200 sales=201")]
    [InlineData("USD sales=200 tax=OUTPUT")]
    [InlineData("USD sales=12345678901 bank=090")]
    [InlineData("USD sales=200 bank=090 tax=OUTPUT")]
    [InlineData("USD sales=200 bank=090\nUSD sales=201 bank=091")]
    public void AccountMap_RefusesInvalidLines(string text)
    {
        var act = () => AccountMapParser.Parse(text);

        act.Should().Throw<FormatException>().WithMessage("*account map*");
    }

    /// <summary>A complete configuration reads.</summary>
    [Fact]
    public void Read_AcceptsAValidConfiguration()
    {
        var settings = SettingsReader.Read(Configuration(Valid()));

        settings.ClientId.Should().Be("client-id");
        settings.RedirectUri.Should().Be(new Uri("https://panel.example.com/cb"));
        settings.Taxes.Count.Should().Be(1);
        settings.ToString().Should().NotContain("client-secret-value").And.NotContain("webhook-key-value");
    }

    /// <summary>A missing or malformed setting is refused, and the message never holds a value.</summary>
    /// <param name="key">The setting to break.</param>
    /// <param name="value">The broken value.</param>
    [Theory]
    [InlineData("clientSecret", "")]
    [InlineData("clientSecret", "has space secret")]
    [InlineData("tokenKey", "c2hvcnQ=")]
    [InlineData("redirectUri", "http://panel.example.com/cb")]
    [InlineData("redirectUri", "https://user:pw@panel.example.com/cb")]
    [InlineData("tenantId", "not-a-guid")]
    [InlineData("accountMap", "USD sales=200")]
    [InlineData("taxMap", "OUTPUT = VAT|abc|GB")]
    public void Read_RefusesInvalidSettings(string key, string value)
    {
        var values = Valid();
        values[SettingKeys.PathOf(key)] = value;

        var act = () => SettingsReader.Read(Configuration(values));

        var message = act.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain(key);
        if (value.Length > 0)
        {
            message.Should().NotContain(value);
        }
    }

    /// <summary>A tax map with one entry per shape parses, and a line is found by the set of its taxes in any order.</summary>
    [Fact]
    public void TaxMap_FindsALineByTheSetOfItsTaxes()
    {
        var map = TaxMapParser.Parse(
            "# taxes\nOUTPUT2 = VAT|20|GB\nOUTPUT3 = State tax|6.5|US-CA + City tax|1|US-CA\nOUTPUT5 = Levy|5|\n");

        map.Count.Should().Be(3);
        map.Find([new TaxRule("vat", 20.00m, "gb")]).Should().Be("OUTPUT2");
        map.Find([new TaxRule("City tax", 1m, "US-CA"), new TaxRule("State tax", 6.50m, "US-CA")]).Should().Be("OUTPUT3");
        map.Find([new TaxRule("Levy", 5m, null)]).Should().Be("OUTPUT5");
        map.Find([]).Should().Be(TaxMap.UntaxedType);
    }

    /// <summary>A tax that differs in name, rate or jurisdiction, or only partly matches a set, is not mapped.</summary>
    [Fact]
    public void TaxMap_DoesNotGuess()
    {
        var map = TaxMapParser.Parse("OUTPUT2 = VAT|20|GB\nOUTPUT3 = State tax|6|US-CA + City tax|1|US-CA");

        map.Find([new TaxRule("VAT", 19m, "GB")]).Should().BeNull();
        map.Find([new TaxRule("VAT", 20m, "IE")]).Should().BeNull();
        map.Find([new TaxRule("VAT", 20m, null)]).Should().BeNull();
        map.Find([new TaxRule("VAT", 20m, "GB"), new TaxRule("State tax", 6m, "US-CA")]).Should().BeNull();
        map.Find([new TaxRule("State tax", 6m, "US-CA")]).Should().BeNull();
    }

    /// <summary>An invalid tax line is refused with its number only.</summary>
    /// <param name="text">The setting text.</param>
    [Theory]
    [InlineData("output = VAT|20|GB")]
    [InlineData("OUTPUT VAT|20|GB")]
    [InlineData("OUTPUT = VAT|20")]
    [InlineData("OUTPUT = VAT|twenty|GB")]
    [InlineData("OUTPUT = VAT|120|GB")]
    [InlineData("OUTPUT = VAT|-1|GB")]
    [InlineData("OUTPUT = VAT|20|gb")]
    [InlineData("OUTPUT = |20|GB")]
    [InlineData("OUTPUT = VAT|20|GB + VAT|20|GB")]
    [InlineData("OUTPUT = VAT|20|GB\nOTHER = vat|20.0|GB")]
    public void TaxMap_RefusesInvalidLines(string text)
    {
        var act = () => TaxMapParser.Parse(text);

        act.Should().Throw<FormatException>().WithMessage("*tax map*");
    }

    /// <summary>The values of a valid configuration.</summary>
    /// <returns>The values by path.</returns>
    private static Dictionary<string, string?> Valid()
    {
        return new Dictionary<string, string?>
        {
            [SettingKeys.PathOf(SettingKeys.ClientId)] = "client-id",
            [SettingKeys.PathOf(SettingKeys.ClientSecret)] = "client-secret-value",
            [SettingKeys.PathOf(SettingKeys.RedirectUri)] = "https://panel.example.com/cb",
            [SettingKeys.PathOf(SettingKeys.WebhookKey)] = "webhook-key-value",
            [SettingKeys.PathOf(SettingKeys.TokenKey)] = TokenKey,
            [SettingKeys.PathOf(SettingKeys.AccountMap)] = "USD sales=200 bank=090",
            [SettingKeys.PathOf(SettingKeys.TaxMap)] = "OUTPUT = VAT|20|GB",
        };
    }

    /// <summary>Builds a configuration.</summary>
    /// <param name="values">The values.</param>
    /// <returns>The configuration.</returns>
    private static IConfiguration Configuration(Dictionary<string, string?> values)
    {
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
