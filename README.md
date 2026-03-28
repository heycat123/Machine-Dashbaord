# MachineDashboard

MachineDashboard is a .NET 9 Blazor-based monitoring system designed to track CNC machine operations using the MTConnect protocol. It provides real-time data collection, program run logging, and automated alerts for critical maintenance tasks like machine probing.

## 🚀 Key Features

- **MTConnect Integration**: Polls live MTConnect agents or local XML snapshots to extract machine execution state and active programs.
- **Automated Data Collection**: A background service (`DataCollectorService`) continuously monitors machines and logs program runs to a SQLite database.
- **Probe Monitoring**: The `ProbeProgramMonitor` ensures that essential "probe" programs are executed within a specific timeframe (e.g., every 12 hours) and sends alerts if they are missed.
- **Email Notifications**: Integrated `EmailSubscriptionService` manages a list of subscribers and sends SMTP alerts for overdue probe programs.
- **Blazor Web UI**: A modern dashboard for managing subscribers and viewing machine status.

## 🛠️ Technology Stack

- **Framework**: .NET 9.0 (ASP.NET Core, Blazor)
- **Database**: Entity Framework Core with SQLite
- **Communication**: MTConnect (XML-based protocol for manufacturing)
- **Background Tasks**: `BackgroundService` for persistent monitoring
- **Email**: SMTP-based notifications

## 📋 Configuration

The application is configured via `appsettings.json` or `machines.json`.

### Machine Configuration
Define the machines to be monitored in the `Machines` section:
```json
{
  "Machines": [
    {
      "Id": "CNC_LATHE_01",
      "Source": "Live",
      "Url": "http://192.168.1.10:5000/current",
      "ProbeProgram": "1011_PROBE",
      "ProgramComponent": "Path",
      "ProgramDataItemId": "program"
    }
  ]
}
```

### SMTP Configuration
Configure your mail server to enable email alerts:
```json
{
  "Smtp": {
    "Host": "smtp.example.com",
    "Port": 587,
    "Username": "alerts@example.com",
    "Password": "YourPassword",
    "From": "alerts@example.com",
    "FromDisplay": "Machine Dashboard Alerts",
    "EnableSsl": true
  }
}
```

## 🏗️ Getting Started

1. **Clone the repository**:
   ```bash
   git clone https://github.com/yourusername/MachineDashboard.git
   ```
2. **Setup Database**:
   The application uses SQLite. Migrations are included. Run the following command in the project directory:
   ```bash
   dotnet ef database update
   ```
3. **Run the Application**:
   ```bash
   dotnet run --project MachineDashbaord
   ```

## 📂 Project Structure

- `MachineDashbaord/Components`: Blazor UI components and pages.
- `MachineDashbaord/Data`: Database context and repositories.
- `MachineDashbaord/Models`: Data entities and configuration models.
- `MachineDashbaord/Services`: Core business logic, MTConnect providers, and email services.
- `MachineDashbaord/Workers`: Background workers for persistent tasks.

## 📄 License

[Insert your chosen license here, e.g., MIT]
