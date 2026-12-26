using System.Text.Json.Serialization;
using ClosVerdeApp.Api.Abstractions.Common.Helpers.Json;
using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Web.Technical.Filters;
using ClosVerdeApp.Api.Web.Technical.Hubs;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using StackExchange.Redis;

namespace ClosVerdeApp.Api.Web.Technical.Extensions;

/// <summary>
///     Api Extensions methods for <see cref="IServiceCollection" />
/// </summary>
public static class ApiExtentions
{
	/// <summary>
	///     Setup Controllers configuration
	/// </summary>
	/// <param name="services"></param>
	/// <returns></returns>
	public static IServiceCollection AddAppControllers(this IServiceCollection services)
	{
		services.AddEndpointsApiExplorer();

		// services.AddSingleton<CustomAuthorizeFilter>();

		services.TryAddSingleton<IHttpContextAccessor, HttpContextAccessor>();

		services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

		services.AddControllers(o =>
				{
					o.Conventions.Add(new ControllerDocumentationConvention());
					o.OutputFormatters.RemoveType<StringOutputFormatter>();
					o.Filters.Add<HttpExceptionFilter>();
				}
			)
			.AddNewtonsoftJson(x =>
			{
				x.SerializerSettings.Formatting = Formatting.None;
				x.SerializerSettings.ContractResolver = new JsonContractResolver();

				// x.SerializerSettings.ContractResolver = new JsonContractResolver();
				x.SerializerSettings.Converters.Add(new StringEnumConverter());
				x.SerializerSettings.NullValueHandling = NullValueHandling.Ignore;
			});

		return services;
	}

	/// <summary>
	///     Setup SignalR configuration
	/// </summary>
	/// <param name="services"></param>
	/// <param name="configuration"></param>
	/// <returns></returns>
	public static IServiceCollection AddAppSignalR(this IServiceCollection services, IConfiguration configuration)
	{
		var signalR = services.AddSignalR(options =>
			{
				options.EnableDetailedErrors = true;
				// The front gives up on a silent server after 20 s (see hub.ts): two missed pings.
				options.KeepAliveInterval = TimeSpan.FromSeconds(10);
			})
			.AddJsonProtocol(options =>
				{
					options.PayloadSerializerOptions.IncludeFields = true;
					options.PayloadSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
					options.PayloadSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
					options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
				}
			);

		// Several instances: an event is raised on one of them while its clients may be connected to another,
		// so events go through Redis. A connection string with serviceName=<master> and the Sentinel endpoints
		// follows failovers. Without a connection string, the application runs on a single instance.
		var redis = configuration.GetConnectionString("Redis");
		if (!string.IsNullOrWhiteSpace(redis))
		{
			signalR.AddStackExchangeRedis(redis, options =>
			{
				options.Configuration.ChannelPrefix = RedisChannel.Literal("clos-verde-app");
				// SignalR subscribes once, right after its first connection. If Redis is down at that moment the
				// connection must fail, so that the next client retries it, instead of staying without subscription.
				options.Configuration.AbortOnConnectFail = true;
				// Notices within seconds that the node of the Redis master is gone, instead of after a minute.
				options.Configuration.KeepAlive = 5;
			});
		}

		services.AddSingleton(typeof(BestEffortBroadcaster<,>));
		services.AddSingleton<IReservationRealtimePublisher, ReservationHubPublisher>();
		services.AddSingleton<IMessageRealtimePublisher, MessageHubPublisher>();
		services.AddSingleton<IFeedbackRealtimePublisher, FeedbackHubPublisher>();
		services.AddSingleton<Microsoft.AspNetCore.SignalR.IUserIdProvider, SubjectUserIdProvider>();

		return services;
	}

	/// <summary>
	///     Setup CORS. In Production, an empty <c>Cors:AllowedOrigins</c> aborts startup; the
	///     permissive <c>AllowAnyOrigin</c> fallback is reserved for non-Production environments.
	/// </summary>
	public static IServiceCollection SetupCors(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
	{
		var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins")
			.Get<string[]>()?
			.Where(origin => !string.IsNullOrWhiteSpace(origin))
			.Select(origin => origin.Trim())
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToArray() ?? [];

		if (allowedOrigins.Length == 0 && environment.IsProduction())
		{
			throw new InvalidOperationException(
				"CORS misconfiguration: Cors:AllowedOrigins must list at least one origin in Production. " +
				"Refusing to fall back to AllowAnyOrigin.");
		}

		services.AddCors(options =>
		{
			options.AddDefaultPolicy(b =>
			{
				if (allowedOrigins.Length > 0)
				{
					b.WithOrigins(allowedOrigins);
					b.AllowAnyHeader();
					b.AllowAnyMethod();
					b.AllowCredentials();
				}
				else
				{
					// Non-Production only — keeps local/dev workflows ergonomic.
					b.AllowAnyOrigin();
					b.AllowAnyHeader();
					b.AllowAnyMethod();
				}
			});
		});

		return services;
	}
}
