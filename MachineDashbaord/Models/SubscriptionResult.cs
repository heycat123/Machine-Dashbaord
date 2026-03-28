namespace MachineDashbaord.Models
{
    // A simple container to return a boolean result and a descriptive message
    public class SubscriptionResult
    {
        public bool Success { get; set; }
        public required string Message { get; set; }
    }
}