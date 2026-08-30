namespace MaterialSteam.App.Lifecycle;

public interface IStartupRegistrationService
{
    bool IsEnabled { get; }

    StartupRegistrationStatus GetStatus();

    void SetEnabled(bool enabled);
}
