using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MachineDashbaord.Models
{
    /// <summary>
    /// Represents an email subscriber who receives notifications for machine events (e.g., probe overdue).
    /// </summary>
    public class Subscriber
    {
        /// <summary>
        /// Unique identifier for the subscriber record.
        /// </summary>
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }
        
        /// <summary>
        /// The email address of the subscriber.
        /// </summary>
        [Required]
        [EmailAddress(ErrorMessage = "Invalid email format.")]
        public required string Email { get; set; }
        
        /// <summary>
        /// Soft Delete Flag: Indicates whether the subscriber is currently active.
        /// </summary>
        public bool IsSubscribed { get; set; } = true;
        
        /// <summary>
        /// The date and time when the subscriber first joined.
        /// </summary>
        public DateTime SubscriptionDate { get; set; } = DateTime.Now;

        /// <summary>
        /// The date and time when the subscriber most recently opted out.
        /// </summary>
        public DateTime? UnsubscribeDate { get; set; }
    }
}