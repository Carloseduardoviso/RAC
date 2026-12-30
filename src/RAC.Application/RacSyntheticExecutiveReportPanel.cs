using System.Globalization;
using System.Net;
using System.Text;
using Executive = RAC.Application.RacSyntheticExecutiveReport;
using Series = RAC.Application.RacSyntheticExecutiveReportSeries;

namespace RAC.Application;

/// <summary>Read-only portable HTML and CSV from the composed fictional series.
/// No host, storage, scripts, credentials, external resources or delivery.</summary>
public static class RacSyntheticExecutiveReportPanel
{
    public sealed record Panel(string Html, string? Csv, string EvidenceSha256)
    {
        public bool RealDataVerified => false;
        public bool TradingAuthorized => false;
        public bool ReportDelivered => false;
    }

    public static Panel Build(Series.Request request, IReadOnlyList<Executive.Observation> observations)
    {
        var report = Series.Build(request, observations);
        var html = new StringBuilder("""
            <!doctype html>
            <html lang="pt-BR">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>RAC | Serie de relatorios executivos</title>
            <style>
            *{box-sizing:border-box}body{margin:auto;max-width:1080px;padding:clamp(12px,4vw,28px);font:16px/1.5 system-ui,sans-serif;color:#eaf0fa;background:#101827}
            h1{font-size:clamp(1.5rem,4vw,2.2rem)}section{margin:16px 0;padding:16px;background:#1b2939;border:1px solid #3d5068;border-radius:12px}
            .warning{color:#ffd197}.table-wrap{overflow:auto;max-width:100%}table{border-collapse:collapse;width:100%}caption{text-align:left;font-weight:700;padding:10px 0}th,td{text-align:left;padding:8px;border-bottom:1px solid #3d5068;overflow-wrap:anywhere}
            a{color:#b4e0ff}code{overflow-wrap:anywhere}a:focus-visible{outline:2px solid #ffd197}
            </style></head>
            <body><header><p>DEMONSTRACAO | SOMENTE LEITURA</p><h1>RAC | Serie de relatorios executivos</h1>
            <p class="warning"><strong>Dados ficticios.</strong> Nenhuma conta, ordem ou fonte real consultada.</p></header><main>
            """);
        html.Append("<p>Ambiente: ").Append(Encode(request.Environment)).Append(" | Carteira: ")
            .Append(Encode(request.Portfolio)).Append("</p>");
        html.Append("<section><h2>Periodos fechados</h2><div class=\"table-wrap\"><table><caption>Situacao por periodo</caption>")
            .Append("<thead><tr><th scope=\"col\">Inicio inclusivo</th><th scope=\"col\">Fim exclusivo</th><th scope=\"col\">Situacao</th><th scope=\"col\">Pendencias declaradas</th></tr></thead><tbody>");
        foreach (var period in report.Periods)
        {
            html.Append("<tr>");
            Cell(html, Date(period.Period.StartInclusive));
            Cell(html, Date(period.Period.EndExclusive));
            Cell(html, period.Status);
            Cell(html, period.Findings.Count == 0 ? "Nenhuma" : string.Join("; ", period.Findings));
            html.Append("</tr>");
        }
        html.Append("</tbody></table></div></section>");
        if (report.Csv is not null)
        {
            html.Append("<section><h2>Indicadores ficticios declarados</h2><div class=\"table-wrap\"><table><caption>Valores por periodo e unidade</caption><thead><tr>");
            foreach (var heading in new[] { "Inicio", "Fim", "Categoria", "Indicador", "Unidade", "Valor" })
                html.Append("<th scope=\"col\">").Append(Encode(heading)).Append("</th>");
            html.Append("</tr></thead><tbody>");
            foreach (var line in report.Csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            {
                // The composed exporter emits a fixed schema with validated tokens and invariant numbers.
                var fields = line.Split(',');
                if (fields.Length != 9) throw new InvalidOperationException("Unexpected fictional report schema.");
                html.Append("<tr>");
                foreach (var field in fields[2..8]) Cell(html, field);
                html.Append("</tr>");
            }
            html.Append("</tbody></table></div><p><a href=\"executive-series-demo.csv\" download>Baixar CSV ficticio</a></p></section>");
        }
        else html.Append("<section><p role=\"status\">Serie incompleta: valores e exportacao indisponiveis.</p></section>");
        html.Append("<section><h2>Identidade documental</h2><p><code>").Append(Encode(report.EvidenceSha256))
            .Append("</code></p><p>Digest de declaracoes ficticias; nao comprova conciliacao real ou homologacao.</p></section></main></body></html>\n");
        return new(html.ToString().Replace("\r\n", "\n", StringComparison.Ordinal), report.Csv, report.EvidenceSha256);
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Encode(string value) => WebUtility.HtmlEncode(value);
    private static void Cell(StringBuilder html, string value) => html.Append("<td>").Append(Encode(value)).Append("</td>");
}
