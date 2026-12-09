namespace AmiIptvPlayer.Domain.Models;

public sealed record EpgProgramme(
    string ChannelId,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    string? Description,
    string? Category,
    string? IconUrl)
{
    public bool IsLiveAt(DateTimeOffset moment) => Start <= moment && moment < End;

    public double? ProgressAt(DateTimeOffset moment)
    {
        if (!IsLiveAt(moment))
        {
            return null;
        }

        double totalSeconds = (End - Start).TotalSeconds;
        double elapsedSeconds = (moment - Start).TotalSeconds;
        return Math.Clamp(elapsedSeconds / totalSeconds, 0, 1);
    }
}
