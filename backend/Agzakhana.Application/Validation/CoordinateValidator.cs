namespace Agzakhana.Application.Validation;

internal static class CoordinateValidator
{
    public static bool HasValidPair(double? latitude, double? longitude)
    {
        if (!latitude.HasValue && !longitude.HasValue)
        {
            return false;
        }

        if (latitude.HasValue != longitude.HasValue)
        {
            throw new ArgumentException("Both latitude and longitude must be provided together.");
        }

        var lat = latitude!.Value;
        var lng = longitude!.Value;

        if (double.IsNaN(lat) || double.IsInfinity(lat) || lat < -90.0 || lat > 90.0)
        {
            throw new ArgumentException("Latitude must be between -90 and 90 degrees.");
        }

        if (double.IsNaN(lng) || double.IsInfinity(lng) || lng < -180.0 || lng > 180.0)
        {
            throw new ArgumentException("Longitude must be between -180 and 180 degrees.");
        }

        return true;
    }
}
