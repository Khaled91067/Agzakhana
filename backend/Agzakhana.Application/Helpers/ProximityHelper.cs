namespace Agzakhana.Application.Helpers;

public static class ProximityHelper
{
    public static int GetTier(bool isOnlineOnly, double? nearestDistanceKm)
    {
        if (isOnlineOnly)
        {
            return 2;
        }

        return nearestDistanceKm.HasValue ? 0 : 1;
    }
}
