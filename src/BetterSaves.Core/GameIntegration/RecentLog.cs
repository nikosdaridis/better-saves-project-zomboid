using System.Globalization;
using BetterSaves.Infrastructure;

namespace BetterSaves.GameIntegration;

/// <summary>
/// Players post these lines where everyone can read them, so nothing in them may name the player.
/// </summary>
public sealed class RecentLog(IBetterSavesLog wholeLog, TimeProvider timeProvider, string userDirectoryPath, string userName) : IBetterSavesLog
{
    private const int KEPT_LINE_COUNT = 5;
    private const int MAXIMUM_LINE_LENGTH = 300;
    private const string CUT_OFF = "...";
    private const string LINE_TIME_FORMAT = "yyyy-MM-dd HH:mm:ss";
    private const string USER_DIRECTORY_STAND_IN = "%USERPROFILE%";
    private const string USER_NAME_STAND_IN = "%USERNAME%";

    private readonly Lock _linesLock = new();
    private RecentLines _recentLines = new([], []);
    private ModChannel? _channel;

    public void Info(string message)
    {
        wholeLog.Info(message);
        Keep(FileLog.INFO_LEVEL, message, isProblem: false);
    }

    public void Warning(string message)
    {
        wholeLog.Warning(message);
        Keep(FileLog.WARNING_LEVEL, message, isProblem: true);
    }

    public void Error(string message, Exception? exception = null)
    {
        wholeLog.Error(message, exception);
        Keep(FileLog.ERROR_LEVEL, FileLog.Describe(message, exception), isProblem: true);
    }

    public void UseChannel(ModChannel channel)
    {
        lock (_linesLock)
        {
            // The file still holds the run before, whose last lines can say why it ended.
            if (_channel is null && channel.TryReadRecentLines() is RecentLines earlierLines)
            {
                _recentLines = new RecentLines(
                    TakeNewest(earlierLines.Problems, _recentLines.Problems),
                    TakeNewest(earlierLines.Lines, _recentLines.Lines));
            }

            _channel = channel;
            WriteLines();
        }
    }

    private void Keep(string level, string message, bool isProblem)
    {
        string line = CutToLength($"{timeProvider.GetLocalNow().ToString(LINE_TIME_FORMAT, CultureInfo.InvariantCulture)} {level} {HideUser(message)}");

        lock (_linesLock)
        {
            _recentLines = new RecentLines(
                isProblem ? TakeNewest(_recentLines.Problems, [line]) : _recentLines.Problems,
                TakeNewest(_recentLines.Lines, [line]));
            WriteLines();
        }
    }

    private void WriteLines()
    {
        // Only the game makes its folder, so until then the lines wait here.
        if (_channel is ModChannel channel && Directory.Exists(channel.DirectoryPath))
        {
            channel.TryWriteRecentLines(_recentLines);
        }
    }

    private static IReadOnlyList<string> TakeNewest(IReadOnlyList<string> earlierLines, IReadOnlyList<string> laterLines) =>
        [.. earlierLines.Concat(laterLines).TakeLast(KEPT_LINE_COUNT)];

    private static string CutToLength(string line) =>
        line.Length <= MAXIMUM_LINE_LENGTH ? line : string.Concat(line.AsSpan(0, MAXIMUM_LINE_LENGTH - CUT_OFF.Length), CUT_OFF);

    private string HideUser(string message)
    {
        string text = userDirectoryPath.Length == 0
            ? message
            : message.Replace(userDirectoryPath, USER_DIRECTORY_STAND_IN, StringComparison.OrdinalIgnoreCase);

        // The folder can have another name than the account.
        return HideWord(HideWord(text, Path.GetFileName(userDirectoryPath)), userName);
    }

    private static string HideWord(string text, string word)
    {
        int wordIndex = word.Length == 0 ? -1 : text.IndexOf(word, StringComparison.OrdinalIgnoreCase);

        while (wordIndex >= 0)
        {
            int wordEnd = wordIndex + word.Length;
            int nextIndex = wordIndex + 1;
            bool isWholeWord = (wordIndex == 0 || !char.IsLetterOrDigit(text[wordIndex - 1]))
                && (wordEnd == text.Length || !char.IsLetterOrDigit(text[wordEnd]));

            if (isWholeWord)
            {
                text = string.Concat(text.AsSpan(0, wordIndex), USER_NAME_STAND_IN, text.AsSpan(wordEnd));
                nextIndex = wordIndex + USER_NAME_STAND_IN.Length;
            }

            wordIndex = text.IndexOf(word, nextIndex, StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }
}
