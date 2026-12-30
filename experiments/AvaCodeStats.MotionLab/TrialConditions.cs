using System.Windows;
using Windows.UI.ViewManagement;

namespace AvaCodeStats.MotionLab;

internal sealed class TrialUnavailableException(string reason) : Exception(reason);

// An eligible trial can be correlated with a presentation trace. Eligibility
// says nothing about which frames made it to the display.
internal sealed record TrialConditions(string Display, string Supply, string Line, bool? Saving,
    bool Remote, bool Animations, int DisplayChanges, int PowerChanges)
{
    public static TrialConditions Read(DisplayPower power) =>
        new(power.State, power.Source, Program.PowerMode(), power.Saving, SystemParameters.IsRemoteSession,
            new UISettings().AnimationsEnabled, power.Changes, power.PowerChanges);

    public bool Ready => Display == "on" && Supply is "AC" or "battery" && Line == Supply &&
        Saving == false && !Remote && Animations && DisplayChanges == 0 && PowerChanges == 0;

    public void RequireReady()
    {
        if (Ready) return;
        throw new TrialUnavailableException("Display conditions unavailable or changed. Check --experimental preflight.");
    }
}
