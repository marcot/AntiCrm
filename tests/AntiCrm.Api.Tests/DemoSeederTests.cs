using AntiCrm.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AntiCrm.Api.Tests;

public class DemoSeederTests
{
    [Fact]
    public async Task CreaDatiFittiziUnaSolaVolta_EMaiSuUnDatabaseConDati()
    {
        using var app = new TestApp();
        await app.ClientAsync();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await DemoSeeder.SeedAsync(db, NullLogger.Instance);
        var aziende = await db.Aziende.CountAsync();
        Assert.Equal(50, aziende);
        Assert.True(await db.Contatti.CountAsync() >= 50);
        Assert.All(await db.Contatti.Where(c => c.Email != null).Select(c => c.Email!).ToListAsync(), e => Assert.EndsWith(".example", e));

        await DemoSeeder.SeedAsync(db, NullLogger.Instance);
        Assert.Equal(aziende, await db.Aziende.CountAsync());
    }
}
