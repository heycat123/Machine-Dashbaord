using System.Net;
using System.Net.Mail;
using MachineDashbaord.Models;
using MachineDashbaord.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MachineDashbaord.Services;

/// <summary>
/// Service for managing email subscriptions and sending notifications via SMTP.
/// Supports single-recipient emails and broadcasting to all active subscribers.
/// </summary>
public class EmailSubscriptionService
{
    private readonly ISubscriberRepository _repository;
    private readonly ILogger<EmailSubscriptionService> _logger;
    private readonly SmtpOptions _smtp;
    // 💡 Inject the ApplicationDbContext directly to allow for direct state manipulation
    private readonly DbContext _context; 

    public EmailSubscriptionService(
        ISubscriberRepository repository,
        ApplicationDbContext context,
        IOptions<SmtpOptions> smtpOptions,
        ILogger<EmailSubscriptionService> logger)
    {
        _repository = repository;
        _context = context;
        _logger = logger;
        _smtp = smtpOptions.Value;
    }

    /// <summary>
    /// Subscribes a new email address or reactivates an existing one.
    /// </summary>
    /// <param name="email">The email address to subscribe.</param>
    /// <returns>A result indicating success or failure with a descriptive message.</returns>
    public async Task<SubscriptionResult> SubscribeAsync(string email)
    {
        // Simple client-side validation check (though DataAnnotations handle most of this)
        if (string.IsNullOrWhiteSpace(email))
        {
            return new SubscriptionResult { Success = false, Message = "Email address cannot be empty." };
        }

        var existing = await _repository.GetByEmailAsync(email);

        if (existing == null)
        {
            // Case 1: New subscriber
            var newSubscriber = new Subscriber { Email = email, IsSubscribed = true, SubscriptionDate = DateTime.Now };
            await _repository.AddAsync(newSubscriber);
            await _repository.SaveChangesAsync();
            
            return new SubscriptionResult { Success = true, Message = $"Success! '{email}' is now subscribed." };
        }
        else if (!existing.IsSubscribed)
        {
            // Case 2: Re-subscribe (Soft Delete reversal)
            
            // CRITICAL FIX: Detach the entity before modification/update.
            // This prevents the conflict with the entity already displayed on the screen.
            var trackedEntity = _context.ChangeTracker.Entries<Subscriber>()
                .FirstOrDefault(e => e.Entity.Id == existing.Id);

            if (trackedEntity != null)
            {
                 trackedEntity.State = EntityState.Detached;
            }

            existing.IsSubscribed = true;
            existing.UnsubscribeDate = null;

            // The repository will attach this modified instance and update it.
            await _repository.UpdateAsync(existing);
            await _repository.SaveChangesAsync();
            
            return new SubscriptionResult { Success = true, Message = $"Success! '{email}' has been re-subscribed." };
        }
        else
        {
            // Case 3: Duplicate active subscriber
            return new SubscriptionResult { Success = false, Message = $"Error: '{email}' is already an active subscriber." };
        }
    }

    /// <summary>
    /// Marks a subscriber as unsubscribed (soft delete).
    /// </summary>
    /// <param name="id">The unique ID of the subscriber.</param>
    /// <returns>True if the operation was successful.</returns>
    public async Task<bool> UnsubscribeAsync(int id)
    {
        // 1. Fetch the entity (it will be tracked by the current DbContext scope)
        var existing = await _repository.GetByIdAsync(id);

        if (existing != null && existing.IsSubscribed)
        {
            // 2. 💥 FIX: Detach the entity before modifying it. 
            // This prevents the conflict with the entity already displayed on the screen.
            var trackedEntity = _context.ChangeTracker.Entries<Subscriber>()
                .FirstOrDefault(e => e.Entity.Id == id);

            if (trackedEntity != null)
            {
                 trackedEntity.State = EntityState.Detached;
            }

            // 3. Update the detached entity (this becomes the new instance to track)
            existing.IsSubscribed = false;
            existing.UnsubscribeDate = DateTime.Now;
            
            // 4. Attach and update the modified instance.
            await _repository.UpdateAsync(existing);
            await _repository.SaveChangesAsync();
            
            return true;
        }
        return false;
    }

    /// <summary>
    /// Permanently deletes a subscriber from the database.
    /// </summary>
    /// <param name="id">The unique ID of the subscriber.</param>
    /// <returns>True if the operation was successful.</returns>
    public async Task<bool> DeleteSubscriberAsync(int id)
    {
        // Check if the entity exists first (optional, but good practice)
        var existing = await _repository.GetByIdAsync(id);
        if (existing == null)
        {
            return false;
        }
        
        // CRITICAL FIX: Detach any tracked entity matching this ID if necessary
        // This is a safety net against the UI's tracked copy (Instance 1).
        var trackedEntity = _context.ChangeTracker.Entries<Subscriber>()
            .FirstOrDefault(e => e.Entity.Id == id);

        if (trackedEntity != null)
        {
             trackedEntity.State = EntityState.Detached;
        }

        // 3. Create a lightweight STUB entity containing only the key.
        // We must provide a value for the 'required' Email property to satisfy the compiler.
        var stubSubscriber = new Subscriber { Id = id, Email = string.Empty };
        
        // 4. Delete the stub entity. The repository knows to attach and delete it.
        await _repository.DeleteAsync(stubSubscriber);
        await _repository.SaveChangesAsync();

        return true;
    }

    /// <summary>
    /// Sends a plain text email to a specific address.
    /// </summary>
    /// <param name="to">Recipient email address.</param>
    /// <param name="subject">Email subject line.</param>
    /// <param name="body">Email message body.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        using var msg = new MailMessage();
        msg.From = new MailAddress(_smtp.From, _smtp.FromDisplay);
        msg.To.Add(to);
        msg.Subject = subject;
        msg.Body = body;
        msg.IsBodyHtml = false;

        using var client = new SmtpClient(_smtp.Host, _smtp.Port)
        {
            EnableSsl = _smtp.EnableSsl,
            Credentials = new NetworkCredential(_smtp.Username, _smtp.Password)
        };

        _logger.LogInformation("Sending email to {To}: {Subject}", to, subject);
        await client.SendMailAsync(msg, ct);
    }

    /// <summary>
    /// Broadcasts an email to all active subscribers.
    /// </summary>
    /// <param name="subject">Email subject line.</param>
    /// <param name="body">Email message body.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task NotifySubscribersAsync(string subject, string body, CancellationToken ct = default)
    {
        var subs = await _repository.GetAllAsync();
        var recipients = subs.Where(s => s.IsSubscribed && !string.IsNullOrWhiteSpace(s.Email))
            .Select(s => s.Email)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (recipients.Count == 0)
        {
            _logger.LogWarning("No active subscribers to notify.");
            return;
        }
        var formatedRecipients = string.Join(", ", recipients); 
        
        try { await SendAsync(formatedRecipients, subject, body, ct); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send to {formatedRecipients}", formatedRecipients);
        }
        
    }
    
    /// <summary>
    /// Retrieves all subscribers from the repository.
    /// </summary>
    public async Task<List<Subscriber>> GetAllSubscribersAsync()
    {
        return await _repository.GetAllAsync();
    }
}
