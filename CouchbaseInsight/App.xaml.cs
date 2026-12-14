using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using CouchbaseInsight.Models;
using CouchbaseInsight.Services;
using CouchbaseInsight.Themes;
using CouchbaseInsight.ViewModels;

namespace CouchbaseInsight;

public partial class App : Application
{
    private readonly CouchbaseService _couchbase = new();
    private bool _defaultProjectLoaded;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Before any window exists, so the first frame is already in the right theme rather than
        // flashing the dictionary that App.xaml happened to merge.
        ThemeManager.Apply(ThemeManager.Preferred());

        var projects = new ProjectStore();
        var window = new MainWindow(projects, project => CreateProjectViewModel(project, projects.DirectoryFor(project)));
        window.Show();
    }

    private MainViewModel CreateProjectViewModel(WorkspaceProject project, string directory)
    {
        var store = new ConnectionStore(new WindowsCredentialStore(), directory, project.Id);
        var profiles = store.Load();
        if (project.Id == Guid.Empty && !_defaultProjectLoaded)
        {
            if (profiles.Count == 0) ImportLegacyConnection(store, profiles);
            _defaultProjectLoaded = true;
        }

        return new MainViewModel(_couchbase, store, profiles,
            new SavedQueryStore(Path.Combine(directory, "queries.json")), directory);
    }

    private static void ImportLegacyConnection(ConnectionStore store, List<ConnectionProfile> profiles)
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddUserSecrets<App>(optional: true)
            .Build();

        // First-run seed: migrate the single appsettings/user-secrets connection into a saved
        // profile so existing users keep their configured connection.
        var settings = config.GetSection("Couchbase").Get<ConnectionSettings>();
        if (settings is not null && !string.IsNullOrWhiteSpace(settings.ConnectionString))
        {
            profiles.Add(new ConnectionProfile
            {
                Name = "Default",
                ConnectionString = settings.ConnectionString,
                Username = settings.Username,
                Password = settings.Password,
                UseNetworkResolutionExternal = settings.UseNetworkResolutionExternal
            });
            store.Save(profiles);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await _couchbase.DisposeAsync();
        base.OnExit(e);
    }
}
