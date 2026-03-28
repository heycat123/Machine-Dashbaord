namespace MachineDashbaord.Models
{
    /// <summary>
    /// Represents a single recorded instance of a program run event collected from an Mtconnect agent.
    /// This entity maps directly to a table in the database.
    /// </summary>
    public class MachineProgramRun
    {
        /// <summary>
        /// The unique primary key for the database record. 
        /// EF Core will automatically configure this as the Primary Key and an identity column.
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// The unique identifier for the machine that generated the data (e.g., "CNC_LATHE_01").
        /// This links the log entry back to the source machine defined in MachineConfig.
        /// </summary>
        public string MachineIdentifier { get; set; }

        /// <summary>
        /// The name of the part program or probing program running on the machine.
        /// This is the key piece of data to query for notifications.
        /// </summary>
        public string ProgramName { get; set; }

        /// <summary>
        /// The timestamp when the program was detected as starting. 
        /// For simplicity in a poll-based system, this is often the time of detection.
        /// </summary>
        public DateTime RunStartTime { get; set; }

        /// <summary>
        /// The calculated duration of the program run. This requires tracking the state 
        /// change from 'ACTIVE' to 'READY' over multiple poll cycles in the service logic.
        /// </summary>
        public TimeSpan RunDuration { get; set; }

        /// <summary>
        /// The moment this record was created and saved to the database. Defaults to UtcNow.
        /// </summary>
        public DateTime LogTime { get; set; } = DateTime.UtcNow;
    }
}