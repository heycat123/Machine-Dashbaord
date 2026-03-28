// Models/SmtpOptions.cs
namespace MachineDashbaord.Models;

public class SmtpOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";   // e.g. "ProbeAlert@Hoerbiger.com"
    public string FromDisplay { get; set; } = "Palletch Machine Alert Sytem";
}