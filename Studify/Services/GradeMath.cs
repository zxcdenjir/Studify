using System.Globalization;

namespace Studify.Services;

/// <summary>
/// Средний балл: процент считается по сумме баллов и сумме максимумов,
/// а числовой средний — по количеству проверенных работ.
/// </summary>
public sealed record GradeAverage(double Percent, double Score, double Max, int Count);

public static class GradeMath
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static GradeAverage? Average(IEnumerable<(int Score, int MaxScore)> results)
    {
        var count = 0;
        double scoreSum = 0;
        double maxSum = 0;

        foreach (var (score, maxScore) in results)
        {
            if (maxScore <= 0)
            {
                continue;
            }

            count++;
            scoreSum += score;
            maxSum += maxScore;
        }

        if (count == 0 || maxSum <= 0)
        {
            return null;
        }

        return new GradeAverage(
            scoreSum / maxSum * 100.0,
            scoreSum / count,
            maxSum / count,
            count);
    }

    /// <summary>Процент среднего балла, округлённый так же, как в подписи «58%».</summary>
    public static int PercentInt(GradeAverage? average) =>
        average is null ? 0 : (int)Math.Clamp(Math.Round(average.Percent, MidpointRounding.AwayFromZero), 0, 100);

    public static string PercentValue(GradeAverage? average) =>
        average is null ? "—" : PercentInt(average).ToString(CultureInfo.InvariantCulture);

    public static string PercentLabel(GradeAverage? average) =>
        average is null ? "—" : $"{PercentValue(average)}%";

    /// <summary>Ширина шкалы среднего балла в процентах для inline-стиля.</summary>
    public static string PercentWidth(GradeAverage? average) =>
        average is null ? "0%" : $"{PercentInt(average).ToString(CultureInfo.InvariantCulture)}%";

    public static string ScoreLabel(GradeAverage? average) =>
        average is null ? "—" : $"{average.Score.ToString("0.#", Ru)} из {average.Max.ToString("0.#", Ru)}";

    public static string Tone(GradeAverage? average) => Tone(average?.Percent);

    public static string Tone(double? percent) => percent switch
    {
        null => "tone-slate",
        >= 75 => "tone-mint",
        >= 50 => "tone-amber",
        _ => "tone-rose"
    };

    public static string TaskPercentLabel(int score, int maxScore) =>
        maxScore > 0 ? $"{(score * 100.0 / maxScore).ToString("0", Ru)}%" : "—";

    public static string SizeLabel(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} Б";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{(bytes / 1024.0).ToString("0.#", Ru)} КБ";
        }

        if (bytes < 1024L * 1024 * 1024)
        {
            return $"{(bytes / (1024.0 * 1024.0)).ToString("0.#", Ru)} МБ";
        }

        return $"{(bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.#", Ru)} ГБ";
    }
}
