namespace ChronoPlay.Services;

public static class HistorialChangeNotifier
{
    public static event Action<DateTime>? Changed;

    public static void Notify(DateTime date) => Changed?.Invoke(date.Date);
}
