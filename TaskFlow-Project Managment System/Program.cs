using TaskFlow_Project_Managment_System.Extensions;
using TaskFlow_Project_Managment_System.Services;
using TaskFlow_Project_Managment_System.Hubs;

namespace TaskFlow_Project_Managment_System
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddTaskFlowServices(builder.Configuration, builder.Environment);

            var app = builder.Build();


            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
            }

            app.UseRouting();
            app.UseStaticFiles();

            app.UseAuthentication();
            app.UseAuthorization();

            app.MapStaticAssets().AllowAnonymous();

            app.MapControllerRoute(
                    name: "default",
                    pattern: "{controller=Home}/{action=Index}/{id?}")
                .WithStaticAssets();
            app.MapHub<NotificationHub>("/notificationHub").RequireAuthorization();

            await SystemRoles.InitializeAsync(app.Services.GetRequiredService<IServiceScopeFactory>());
            await app.RunAsync();
        }
    }
}