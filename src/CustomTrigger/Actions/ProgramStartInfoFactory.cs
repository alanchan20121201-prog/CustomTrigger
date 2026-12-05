using System.Diagnostics;
using System.Text.Json;

namespace CustomTrigger.Actions;

public static class ProgramStartInfoFactory
{
    public static ProcessStartInfo Create(string executablePath, string? arguments, string? workingDirectory,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path is required.", nameof(executablePath));
        }

        string fileName = executablePath;
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                ? Path.GetDirectoryName(fileName) ?? Environment.CurrentDirectory
                : workingDirectory
        };

        foreach (string argument in ParseArguments(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach ((string key, string value) in environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        return startInfo;
    }

    public static IReadOnlyList<string> ParseArguments(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return [];
        }

        string trimmed = arguments.Trim();
        if (trimmed.StartsWith('['))
        {
            try
            {
                return JsonSerializer.Deserialize<List<string>>(trimmed) ?? [];
            }
            catch (JsonException exception)
            {
                throw new ArgumentException("參數若使用 JSON，必須是字串陣列。", nameof(arguments), exception);
            }
        }

        return trimmed.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    }
}
