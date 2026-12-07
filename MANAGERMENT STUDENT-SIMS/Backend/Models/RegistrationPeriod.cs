namespace MANAGERMENT_STUDENT_SIMS.Models;

public enum RegistrationPeriodStatus { Open, Closed, Paused }

public sealed class RegistrationPeriod
{
    public int Id { get; set; }
    public string SemesterName { get; set; } = string.Empty;
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public RegistrationPeriodStatus Status { get; set; } = RegistrationPeriodStatus.Closed;
}
