using ClosVerdeApp.Api.Adapters.Mongo.Technical;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.Integration;

public sealed class MongoClientFactoryTests
{
	[Theory]
	[InlineData("mongodb://localhost/db", 10)]
	[InlineData("mongodb://localhost/db?socketTimeoutMS=45000", 45)]
	[InlineData("mongodb://localhost/db?socketTimeoutMS=0", 0)]
	public void OperationsAreBoundedUnlessTheConnectionStringDecides(string connectionString, int expectedSeconds) =>
		MongoClientFactory.Create(connectionString).Client.Settings.SocketTimeout.ShouldBe(TimeSpan.FromSeconds(expectedSeconds));
}
