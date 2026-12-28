using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using App.API.Authentication;
using App.Core.Exceptions;
using ModelContextProtocol.Protocol;

namespace App.API.Mcp;

public static class McpToolResultHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    public static IDisposable? BeginUserScope(ClaimsPrincipal? user)
    {
        string? userId =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user?.FindFirst("sub")?.Value;

        return !string.IsNullOrWhiteSpace(userId)
            ? McpUserContextAccessor.BeginScope(userId)
            : null;
    }

    public static string SerializeJson(object? payload) =>
        payload is null ? "{}" : JsonSerializer.Serialize(payload, JsonOptions);

    public static async Task<CallToolResult> ExecuteAsync(
        ClaimsPrincipal? user,
        Func<Task<object?>> action
    )
    {
        using var scope = BeginUserScope(user);

        try
        {
            var payload = await action();
            var json = SerializeJson(payload);
            return new CallToolResult
            {
                IsError = false,
                Content = [new TextContentBlock { Text = json }],
            };
        }
        catch (DomainValidationException ex)
        {
            return Error(ex.Message);
        }
        catch (NotFoundException ex)
        {
            return Error(ex.Message);
        }
        catch (ConflictException ex)
        {
            return Error(ex.Message);
        }
        catch (ForbiddenException ex)
        {
            return Error(ex.Message);
        }
        catch (Exception ex)
        {
            return Error($"An error occurred executing the tool: {ex.Message}");
        }
    }

    public static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}
