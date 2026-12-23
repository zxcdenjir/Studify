using System.Text;
using Studify.Services;

namespace Studify.Tests;

public class CsvExportTests
{
    [Fact]
    public void Build_WritesUtf8BomSemicolonAndEscaping()
    {
        var bytes = CsvExport.Build(
            ["Студент", "Комментарий"],
            [
                ["Иванов; Пётр", "Строка \"в кавычках\""],
                ["Петров", "обычный текст"]
            ]);

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());

        var text = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("Студент;Комментарий", lines[0]);
        Assert.Equal("\"Иванов; Пётр\";\"Строка \"\"в кавычках\"\"\"", lines[1]);
        Assert.Equal("Петров;обычный текст", lines[2]);
    }

    [Fact]
    public void Build_HandlesEmptyRowsAndNulls()
    {
        var bytes = CsvExport.Build(["A", "B"], [[null, ""]]);

        var text = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());
        Assert.Equal("A;B\r\n;\r\n", text);
    }
}
