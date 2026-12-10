using System.Diagnostics.Eventing.Reader;
using Crashlens.Core;

namespace Crashlens;

/// <summary>Reads crash-related events from the Windows System log.</summary>
public static class EventSource
{
    public static List<CrashEvent> Read(int days = 180)
    {
        long ms = (long)TimeSpan.FromDays(days).TotalMilliseconds;
        string ids = string.Join(" or ", EventParser.EventIds.Select(i => $"EventID={i}"));
        string xpath = $"*[System[({ids}) and TimeCreated[timediff(@SystemTime) <= {ms}]]]";

        var found = new List<CrashEvent>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath));
            for (var rec = reader.ReadEvent(); rec is not null; rec = reader.ReadEvent())
            {
                using (rec)
                {
                    try
                    {
                        if (EventParser.Parse(rec.ToXml()) is { } e) found.Add(e);
                    }
                    catch (System.Xml.XmlException) { }
                }
            }
        }
        catch (EventLogException) { }
        catch (UnauthorizedAccessException) { }
        return EventParser.Merge(found);
    }
}
