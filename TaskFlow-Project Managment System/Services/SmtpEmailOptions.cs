namespace TaskFlow_Project_Managment_System.Services;

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string FromAddress { get; set; } = string.Empty;
    public string FromDisplayName { get; set; } = "TaskFlow";
    public string? Username { get; set; }
    public string? Password { get; set; }
}
