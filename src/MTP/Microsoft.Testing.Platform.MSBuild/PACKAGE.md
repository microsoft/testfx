# Microsoft.Testing.Platform.MSBuild

Microsoft.Testing.Platform.MSBuild provides the MSBuild tasks needed for [Microsoft.Testing.Platform](https://www.nuget.org/packages/Microsoft.Testing.Platform), including entry-point generation and test configuration file support.

Microsoft.Testing.Platform is open source. You can find `Microsoft.Testing.Platform.MSBuild` code in the [microsoft/testfx](https://github.com/microsoft/testfx) GitHub repository.

## Install the package

```dotnetcli
dotnet add package Microsoft.Testing.Platform.MSBuild
```

## Usage

No manual API call is required. Referencing the package imports its MSBuild integration, which generates the test application entry point and copies `testconfig.json` to the output directory. Test framework packages normally reference this package transitively.

Command-line option argument defaults can be authored directly in `testconfig.json`:

```json
{
  "commandLineOptionDefaults": {
    "report-trx-filename": "{asm}.trx"
  }
}
```

SDKs and shared build infrastructure can supply the same defaults through MSBuild:

```xml
<ItemGroup>
  <TestingPlatformCommandLineOptionDefault Include="report-trx-filename" Value="{asm}.trx" />
</ItemGroup>
```

These defaults are passive: they do not enable `--report-trx` or any other feature. An explicit command-line value or active `commandLineOptions` entry takes precedence. If both `testconfig.json` and MSBuild define the same default, the value in `testconfig.json` wins.

### Multithreaded MSBuild

On MSBuild versions supporting `-mt`, configuration-file generation and self-registered extension source generation run in-process without depending on the process working directory. Older MSBuild versions continue to run the same tasks normally. Other tasks in this package may still require an isolated TaskHost.

### MSBuild test output logs

The MSBuild test task writes its output log in the test application's results directory, including a custom `--results-directory`. The first run uses `<assembly>_<framework>_<architecture>.log`. If that file already exists, a new log with a unique suffix is created in the same directory; existing files and file links are not overwritten. If a log cannot be created safely, the task reports an MSBuild error.

The task's IPC listener allows only the current user. This protection also applies to the packaged `netstandard2.0` task when loaded by a modern .NET host; .NET Framework on Windows uses an owner-only pipe ACL.

### Generate an application-owned host entry point

Set `TestingPlatformHostFactory` to a fully qualified parameterless static method returning `Task<IHost>`:

```xml
<PropertyGroup>
  <TestingPlatformHostFactory>Contoso.Tests.TestHost.CreateHost</TestingPlatformHostFactory>
  <TestingPlatformOpenTelemetryMode>HostOwned</TestingPlatformOpenTelemetryMode>
</PropertyGroup>
```

The generated C#, Visual Basic, or F# entry point awaits one fresh, unstarted host, invokes `IHost.RunTestingPlatformAsync`, and disposes the host after MTP stops it, using asynchronous disposal when the host implements `IAsyncDisposable`. MTP arguments are never passed to the factory or Generic Host configuration. The ordinary generated source remains unchanged when `TestingPlatformHostFactory` is unset.

Hosted generation requires compatible `Microsoft.Testing.Extensions.Hosting` and generated self-registration. `HostOwned` additionally requires `Microsoft.Testing.Extensions.OpenTelemetry`; it auto-registers only `AddTestingPlatformDiagnostics()` and never creates a provider, exporter, resource identity, or dependency-injection container.

## About

This package provides:

- **Entry-point generation**: generates standalone or application-hosted C#, Visual Basic, and F# entry points for Microsoft.Testing.Platform test projects
- **Configuration file support**: generates `$(AssemblyName).testconfig.json` from the project configuration and any `TestingPlatformCommandLineOptionDefault` items
- **`dotnet test` compatibility**: enables running MTP-based test projects through the VSTest-based `dotnet test` command on .NET SDKs

This package is typically **not referenced directly**. Instead, test framework packages (such as [MSTest](https://www.nuget.org/packages/MSTest)) reference it automatically.

## Documentation

For this package, see <https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro#use-dotnet-test>.

For comprehensive documentation, see <https://aka.ms/testingplatform>.

## Feedback & contributing

Microsoft.Testing.Platform is an open source project. Provide feedback or report issues in the [microsoft/testfx](https://github.com/microsoft/testfx/issues) GitHub repository.
