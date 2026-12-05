namespace TaskFlow_Project_Managment_System.Services;

public interface IAccountEmailSender
{
    Task SendAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default);
}
