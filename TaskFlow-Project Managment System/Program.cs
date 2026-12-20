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

            // Keep deployment values out of Git while retaining environment and User Secrets overrides.
            var sources = builder.Configuration.Sources;
            var defaults = sources.OfType<Microsoft.Extensions.Configuration.Json.JsonConfigurationSource>()
                .First(source => source.Path == "appsettings.json");
            sources.Insert(sources.IndexOf(defaults) + 1,
                new Microsoft.Extensions.Configuration.Json.JsonConfigurationSource
                {
                    FileProvider = defaults.FileProvider,
                    Path = "appsettings.Local.json",
                    Optional = true,
                    ReloadOnChange = defaults.ReloadOnChange
                });

            builder.Services.AddTaskFlowServices(builder.Configuration, builder.Environment);

            var app = builder.Build();


            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseAccountHttps();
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
