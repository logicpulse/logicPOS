namespace LogicPOS.Core.FrontOffice;

/// <summary>
/// Closed-day guard for front-office commands.
/// BackOffice stays available; a new sale does not start until the day is open.
/// </summary>
public static class ClosedDayCommandGate
{
    public static bool Allows(ClosedDayCommand command, bool dayOpen)
        => command == ClosedDayCommand.BackOffice || dayOpen;
}

public enum ClosedDayCommand
{
    BackOffice,
    NewSale
}
