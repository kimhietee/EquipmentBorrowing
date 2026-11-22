using System;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using EquipmentBorrowing.Desktop.Services;
using EquipmentBorrowing.Desktop.ViewModels;
using EquipmentBorrowing.Desktop.Views;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EquipmentBorrowing.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false)
                .AddEnvironmentVariables()
                .Build();

            var apiBaseUrl = configuration["Api:BaseUrl"] ?? "http://localhost:5112";

            var services = new ServiceCollection();

            services.AddHttpClient<IEquipmentBorrowingApiClient, EquipmentBorrowingApiClient>(client =>
            {
                client.BaseAddress = new Uri(apiBaseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(10);
            });

            services.AddSingleton<EquipmentViewModel>();
            services.AddSingleton<MultiCheckoutViewModel>();
            services.AddSingleton<BorrowingsViewModel>();
            services.AddSingleton<BorrowingSearchViewModel>();
            services.AddSingleton<HistoryViewModel>();
            services.AddSingleton<StudentsViewModel>();
            services.AddSingleton<MainViewModel>();

            var rootProvider = services.BuildServiceProvider();

            var apiClient = rootProvider.GetRequiredService<IEquipmentBorrowingApiClient>();
            bool connected = Task.Run(async () =>
            {
                var health = await apiClient.CheckHealthAsync();
                return health.Success;
            }).GetAwaiter().GetResult();

            var mainViewModel = rootProvider.GetRequiredService<MainViewModel>();
            mainViewModel.ConfigureStartupState(
                connected,
                connected ? null : $"Could not reach the API at {apiBaseUrl}. Ensure the API is running and click Retry Connection.");

            desktop.MainWindow = new MainWindow
            {
                DataContext = mainViewModel,
            };
            desktop.Exit += (_, _) => rootProvider.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
