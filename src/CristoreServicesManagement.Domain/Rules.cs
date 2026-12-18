namespace CristoreServicesManagement.Domain;

public static class Rules
{
    public static void Text(string? value, string field, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max)
            throw new ArgumentException($"{field} is required and must be at most {max} characters.");
    }

    public static void Amount(decimal value, bool positive = false)
    {
        if (decimal.Round(value, 2) != value || value < -9999999999999999.99m || value > 9999999999999999.99m || (positive && value <= 0))
            throw new ArgumentException("Amount must have at most two decimal places and be within the supported range; charges must be positive.");
    }

    public static void BusinessDate(DateTime value, DateTime today, bool allowFuture = false)
    {
        if (value.TimeOfDay != TimeSpan.Zero || value < new DateTime(1900, 1, 1) || (!allowFuture && value.Date > today.Date))
            throw new ArgumentException("Use a valid business date, without a time; opening dates cannot be in the future.");
    }
}
