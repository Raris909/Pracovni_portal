using System.Text.Json.Serialization;

namespace Portal.Contracts.Notifications;

public sealed record NotificationPreferences(
    [property: JsonRequired] bool Chat = true,
    [property: JsonRequired] bool Applications = true,
    [property: JsonRequired] bool Interviews = true,
    [property: JsonRequired] bool Team = true,
    [property: JsonRequired] bool Reminder24Hours = true,
    [property: JsonRequired] bool Reminder1Hour = true,
    int FirstReminderMinutes = 1440,
    int SecondReminderMinutes = 60)
{
    public const int MaxMinutes = 7 * 24 * 60;

    public string? TimingError()
    {
        if (FirstReminderMinutes is < 1 or > MaxMinutes || SecondReminderMinutes is < 1 or > MaxMinutes)
            return "Předstih musí být od 1 minuty do 7 dnů.";
        if (Reminder24Hours && Reminder1Hour && FirstReminderMinutes == SecondReminderMinutes)
            return "Zvolte dva různé časy nebo jednu připomínku vypněte.";
        return null;
    }
}
