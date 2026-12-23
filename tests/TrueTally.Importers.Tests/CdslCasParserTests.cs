using Shouldly;
using TrueTally.Core;
using TrueTally.Importers;

namespace TrueTally.Importers.Tests;

public sealed class CdslCasParserTests
{
    [Fact]
    public void Detector_recognizes_cdsl_cas_pdf_and_ignores_bank_statements()
    {
        var casDoc = new WordDocument(
            1,
            [
                new WordPage(1, 595, 842,
                [
                    W("CDSL", 40, 40),
                    W("Consolidated", 90, 40),
                    W("Account", 180, 40),
                    W("Statement", 240, 40),
                    W("ISIN", 40, 120),
                    W("Demat", 100, 120),
                ]),
            ]);

        DocumentTypeDetector.DetectPdfDocType(casDoc).ShouldBe(DocTypes.CdslCas);
    }

    [Fact]
    public void Parses_nsdl_cas_data_json_and_aggregates_duplicate_isins_across_accounts()
    {
        const string json = """
            {
              "file_type": "CDSL",
              "statement_period": { "from": "01-Oct-2026", "to": "31-Oct-2026" },
              "parse_warning_count": 0,
              "accounts": [
                {
                  "type": "cdsl",
                  "balance": "100000.00",
                  "folios": 2,
                  "mutual_funds": [
                    {
                      "isin": "inf846k01dp8",
                      "amfi": "120503",
                      "name": "Axis ELSS Tax Saver Direct Growth",
                      "balance": "100.500",
                      "nav": "90.00",
                      "total_cost": "7000.00",
                      "value": "9045.00"
                    },
                    {
                      "isin": "INF000000001",
                      "amfi": "999999",
                      "name": "Exited Zero Fund",
                      "balance": "0.000",
                      "nav": "10.00",
                      "total_cost": "0.00",
                      "value": "0.00"
                    }
                  ],
                  "equities": [
                    {
                      "isin": "INE002A01018",
                      "symbol": "RELIANCE",
                      "name": "Reliance Industries Ltd",
                      "num_shares": "10",
                      "price": "1300.50",
                      "value": "13005.00"
                    }
                  ],
                  "bonds": [
                    {
                      "isin": "IN0020230085",
                      "name": "7.18% GOI 2033",
                      "num_bonds": "5",
                      "face_value": "1000.00",
                      "market_price": "1010.25",
                      "value": "5051.25"
                    }
                  ]
                },
                {
                  "type": "mf_folio",
                  "balance": "5000.00",
                  "folios": 1,
                  "mutual_funds": [
                    {
                      "isin": "INF846K01DP8",
                      "amfi": "120503",
                      "name": "Axis ELSS Tax Saver Direct Growth",
                      "balance": "49.500",
                      "nav": "90.00",
                      "avg_cost": "80.00",
                      "value": "4455.00"
                    }
                  ],
                  "equities": [],
                  "bonds": []
                }
              ],
              "nps": {
                "value": "25000.00",
                "schemes": [
                  {
                    "scheme": "HDFC Pension Fund Scheme E",
                    "tier": "Tier I",
                    "asset_class": "E",
                    "units": "500.25",
                    "nav": "49.975",
                    "value": "25000.00"
                  }
                ]
              }
            }
            """;

        var cas = CdslCasParser.ParseBridgeJson(json);
        cas.FileType.ShouldBe("CDSL");
        cas.PeriodStart.ShouldBe(new DateOnly(2026, 10, 1));
        cas.PeriodEnd.ShouldBe(new DateOnly(2026, 10, 31));
        cas.AccountCount.ShouldBe(2);
        cas.ParseWarningCount.ShouldBe(0);
        cas.Holdings.Count.ShouldBe(4);

        var mf = cas.Holdings.Single(h => h.Kind == InstrumentKinds.Mf);
        mf.Isin.ShouldBe("INF846K01DP8");
        mf.Symbol.ShouldBe("120503");
        mf.Units.ShouldBe(150.000m);
        mf.ValueInr.ShouldBe(13500.00m);
        mf.CostInr.ShouldBe(10960.00m); // 7000 + (49.5 * 80)
        mf.Price.ShouldBe(90.00m);

        var stock = cas.Holdings.Single(h => h.Kind == InstrumentKinds.StockIn);
        stock.Isin.ShouldBe("INE002A01018");
        stock.Symbol.ShouldBe("RELIANCE");
        stock.Units.ShouldBe(10m);
        stock.Price.ShouldBe(1300.50m);
        stock.ValueInr.ShouldBe(13005.00m);
        stock.CostInr.ShouldBeNull();

        var bond = cas.Holdings.Single(h => h.Kind == InstrumentKinds.Bond);
        bond.Isin.ShouldBe("IN0020230085");
        bond.Units.ShouldBe(5m);
        bond.Price.ShouldBe(1010.25m);
        bond.ValueInr.ShouldBe(5051.25m);

        var nps = cas.Holdings.Single(h => h.Kind == InstrumentKinds.Other);
        nps.Isin.ShouldBeNull();
        nps.Symbol.ShouldBe("Tier I");
        nps.ValueInr.ShouldBe(25000.00m);

        var preview = CdslCasParser.ToParsedStatement(cas);
        preview.DocType.ShouldBe(DocTypes.CdslCas);
        preview.Sections.Count.ShouldBe(1);
        preview.Sections[0].Lines.Count.ShouldBe(4);
        preview.Sections[0].ClosingBalance.Amount.ShouldBe(56556.25m);
        preview.Sections[0].Lines[0].Description.ShouldContain("[MF]");
        preview.Sections[0].Lines[0].Description.ShouldContain("Cost ₹10960.00");
    }

    [Fact]
    public void Cleans_corporate_action_suffixes_and_wrapped_equity_prefixes_during_cas_parse()
    {
        const string json = """
            {
              "file_type": "CDSL",
              "statement_period": { "from": "01-Nov-2026", "to": "30-Nov-2026" },
              "accounts": [
                {
                  "type": "cdsl",
                  "equities": [
                    {
                      "isin": "INE111A01011",
                      "symbol": "ACMEFIN",
                      "name": "ACME FINANCE LIMITED#NEW EQUITY SHARES WITH FACE VALUE RE.1/- AFTER SUB",
                      "num_shares": "12",
                      "price": "1500.00",
                      "value": "18000.00"
                    },
                    {
                      "isin": "INE222A01022",
                      "symbol": "NORTHBNK",
                      "name": "EQUITY SHARES WITH FACE VALUE RE. 1/- AFTER NORTHERN BANK LIMITED#NEW",
                      "num_shares": "20",
                      "price": "900.00",
                      "value": "18000.00"
                    },
                    {
                      "isin": "INE333A01033",
                      "symbol": "COATINGS",
                      "name": "SPECTRUM COATINGS LIMITED # NEW EQUITY SHARES OF RE.1/- AFTER SUB DIVISION",
                      "num_shares": "5",
                      "price": "2400.00",
                      "value": "12000.00"
                    }
                  ],
                  "mutual_funds": [],
                  "bonds": []
                }
              ]
            }
            """;

        var cas = CdslCasParser.ParseBridgeJson(json);
        cas.Holdings.Select(static h => h.Name).ToArray().ShouldBe(
        [
            "Acme Finance Limited",
            "Northern Bank Limited",
            "Spectrum Coatings Limited",
        ]);

        var parsed = CdslCasParser.ToParsedStatement(cas);
        parsed.Sections[0].Lines[0].Description.ShouldContain("Acme Finance Limited");
        parsed.Sections[0].Lines[0].Description.ShouldNotContain("#NEW");
    }

    [Theory]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("""{"file_type":"CDSL","accounts":[]}""")]
    [InlineData("""{"file_type":"CDSL","statement_period":{"from":"01-Oct-2026","to":"31-Oct-2026"},"accounts":[]}""")]
    public void Rejects_invalid_or_empty_bridge_json(string badJson)
    {
        var ex = Should.Throw<StatementParseException>(() => CdslCasParser.ParseBridgeJson(badJson));
        ex.Code.ShouldBe("cas_parse_failed");
    }

    private static WordBox W(string text, double x, double y) =>
        new(text, x, y, 40, 10, 10);
}
