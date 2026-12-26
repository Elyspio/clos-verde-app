using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>One API pod: the real application in its own process, so it can be killed like a node that loses power.</summary>
public sealed class ApiInstance : IAsyncDisposable
{
	private readonly Process _process;
	private readonly ConcurrentQueue<string> _output = new();

	private ApiInstance(Process process, string url)
	{
		_process = process;
		Url = url;
		_process.OutputDataReceived += (_, line) => Append(line.Data);
		_process.ErrorDataReceived += (_, line) => Append(line.Data);
		_process.BeginOutputReadLine();
		_process.BeginErrorReadLine();
	}

	public string Url { get; }

	public static ApiInstance Launch(string mongo, string? redis, string authority)
	{
		var url = $"http://127.0.0.1:{FreePort()}";
		var start = new ProcessStartInfo("dotnet", ["ClosVerdeApp.Api.Web.dll"])
		{
			WorkingDirectory = AppContext.BaseDirectory,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
			Environment =
			{
				["ASPNETCORE_ENVIRONMENT"] = "Development", // plain HTTP authority
				["ASPNETCORE_URLS"] = url,
				["ConnectionStrings__MongoDB"] = mongo,
				["ConnectionStrings__Redis"] = redis ?? string.Empty,
				["Keycloak__Authority"] = authority,
				["Keycloak__ClientId"] = FakeKeycloak.ClientId,
				["Reservation__ScannerInterval"] = "00:00:05",
			},
		};
		return new ApiInstance(Process.Start(start)!, url);
	}

	public async Task WaitUntilHealthy()
	{
		using var client = new HttpClient();
		var deadline = Stopwatch.StartNew();
		while (deadline.Elapsed < TimeSpan.FromSeconds(60) && !_process.HasExited)
		{
			try
			{
				if ((await client.GetAsync($"{Url}/health")).IsSuccessStatusCode) return;
			}
			catch (HttpRequestException)
			{
				// Not listening yet.
			}
			await Task.Delay(100);
		}
		throw new InvalidOperationException($"The API instance did not start:\n{string.Join('\n', _output)}");
	}

	public HttpClient CreateClient(string token) => new()
	{
		BaseAddress = new Uri(Url),
		DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
	};

	/// <summary>Connects as the front does: a single WebSocket request, without negotiation.</summary>
	public async Task<HubListener> Listen(string hub, string eventName, string token)
	{
		var connection = new HubConnectionBuilder()
			.WithUrl($"{Url}/hubs/{hub}", options =>
			{
				options.AccessTokenProvider = () => Task.FromResult<string?>(token);
				options.SkipNegotiation = true;
				options.Transports = HttpTransportType.WebSockets;
			})
			.Build();
		var listener = new HubListener(connection, eventName);
		try
		{
			await connection.StartAsync();
			return listener;
		}
		catch
		{
			await listener.DisposeAsync();
			throw;
		}
	}

	/// <summary>Power cut: no SIGTERM, no clean-up.</summary>
	public async Task Kill()
	{
		if (_process.HasExited) return;
		_process.Kill();
		await _process.WaitForExitAsync();
	}

	public async ValueTask DisposeAsync()
	{
		await Kill();
		_process.Dispose();
	}

	private void Append(string? line)
	{
		if (line is null) return;
		_output.Enqueue(line);
		if (_output.Count > 200) _output.TryDequeue(out _);
	}

	private static int FreePort()
	{
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint)listener.LocalEndpoint).Port;
	}
}

/// <summary>Records the payloads of one hub event.</summary>
public sealed class HubListener : IAsyncDisposable
{
	private readonly HubConnection _connection;
	private readonly ConcurrentQueue<string> _events = new();

	public HubListener(HubConnection connection, string eventName)
	{
		_connection = connection;
		var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		connection.Closed += _ =>
		{
			closed.TrySetResult();
			return Task.CompletedTask;
		};
		Closed = closed.Task;
		var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		connection.On("Ready", () => ready.TrySetResult());
		Ready = ready.Task;
		// ReadReceiptUpdated carries two arguments, every other event a single object.
		if (eventName == "ReadReceiptUpdated")
			connection.On<JsonElement, JsonElement>(eventName, (topicId, at) => _events.Enqueue($"{topicId} {at}"));
		else
			connection.On<JsonElement>(eventName, change => _events.Enqueue(change.GetRawText()));
	}

	/// <summary>Completes when the server closes the connection or disappears.</summary>
	public Task Closed { get; }

	/// <summary>Completes when the hub announces that events flow: the signal the front waits for before it reloads its data.</summary>
	public Task Ready { get; }

	public int Total => _events.Count;

	public int Count(Guid id) => _events.Count(e => e.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase));

	public Task WaitFor(Guid id, TimeSpan? timeout = null) =>
		Eventually.True(() => Task.FromResult(Count(id) > 0), timeout ?? TimeSpan.FromSeconds(10), $"event about {id}");

	public ValueTask DisposeAsync() => _connection.DisposeAsync();
}

public static class Eventually
{
	public static async Task True(Func<Task<bool>> condition, TimeSpan timeout, string what)
	{
		var elapsed = Stopwatch.StartNew();
		while (!await condition())
		{
			if (elapsed.Elapsed > timeout) throw new TimeoutException($"Not observed within {timeout.TotalSeconds:0} s: {what}");
			await Task.Delay(50);
		}
	}
}
