using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;

namespace CristoreServicesManagement.Tests;

// M33: optional garbage pickup day (Monday to Saturday) per customer, saved on create and edit, listed, sorted and filtered.
[Collection("Internal tenant SQL")]
public sealed class PickupDayTests(IsolatedTenantDatabases databases)
{
    private sealed record Setup(TenantApiHost Host, HttpClient Client, int Estate) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { Client.Dispose(); await Host.DisposeAsync(); }
    }

    private async Task<Setup> Start()
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return new(host, client, await M13.Estate(databases.TenantA));
    }

    private static string Phone() => "07" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    // Account date and first payment month are today's, so the balance row is this year's (no first payment year question).
    private static CustomerInput Input(int estate, string? day) =>
        new("pickup test " + Guid.NewGuid().ToString("N")[..6], "PICKUP TEST", Phone(), "", "Active", DateTime.Today, "Cash", estate, "H1", "", 1, 300, null, 0,
            true, false, CustomerRules.Months[DateTime.Today.Month - 1], null, null, day);

    private static Task<CustomerPage> List(HttpClient client, int estate, string query) =>
        client.GetFromJsonAsync<CustomerPage>($"/api/customers?estateId={estate}&take=100&{query}")!;

    [InternalSqlFact]
    public async Task CreateEditAndClearPickupDay()
    {
        await using var s = await Start();
        var created = await M12.Read<CustomerView>(await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, "wednesday")), HttpStatusCode.Created);
        Assert.Equal("Wednesday", created.PickupDay);

        var original = Input(s.Estate, null) with
        {
            Name = created.Name, MpesaName = created.MpesaName!, Contact1 = created.Contact1, AccountDate = created.AccountDate,
            FirstPaymentMonth = created.FirstPaymentMonth, HouseNo = created.HouseNo
        };
        // An older browser copy without the field (null) keeps the stored day.
        var kept = await M12.Read<CustomerView>(await s.Client.PutAsJsonAsync($"/api/customers/{created.Id}",
            new CustomerUpdate(original with { PickupDay = "Wednesday" }, original)), HttpStatusCode.OK);
        Assert.Equal("Wednesday", kept.PickupDay);

        var moved = await M12.Read<CustomerView>(await s.Client.PutAsJsonAsync($"/api/customers/{created.Id}",
            new CustomerUpdate(original with { PickupDay = "Wednesday" }, original with { PickupDay = "Saturday" })), HttpStatusCode.OK);
        Assert.Equal("Saturday", moved.PickupDay);

        // "" clears it (Not set).
        var cleared = await M12.Read<CustomerView>(await s.Client.PutAsJsonAsync($"/api/customers/{created.Id}",
            new CustomerUpdate(original with { PickupDay = "Saturday" }, original with { PickupDay = "" })), HttpStatusCode.OK);
        Assert.Null(cleared.PickupDay);
    }

    [InternalSqlFact]
    public async Task SundayOrUnknownDayIs400()
    {
        await using var s = await Start();
        foreach (var day in new[] { "Sunday", "Funday" })
        {
            var response = await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, day));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("Pick a day from Monday to Saturday.", await response.Content.ReadAsStringAsync());
        }
    }

    [InternalSqlFact]
    public async Task ListFiltersByDayOrNotSetAndSortsByDay()
    {
        await using var s = await Start();
        foreach (var day in new[] { "Tuesday", "Monday", null, "Tuesday" })
            await M12.Read<CustomerView>(await s.Client.PostAsJsonAsync("/api/customers", Input(s.Estate, day)), HttpStatusCode.Created);

        var tuesday = await List(s.Client, s.Estate, "pickupDay=Tuesday");
        Assert.Equal(2, tuesday.Total);
        Assert.All(tuesday.Items, x => Assert.Equal("Tuesday", x.PickupDay));

        var none = await List(s.Client, s.Estate, "pickupDay=none");
        Assert.Equal(1, none.Total);
        Assert.Null(none.Items[0].PickupDay);

        // Sorted by weekday order (Monday first), not by name; not set sorts last.
        var sorted = await List(s.Client, s.Estate, "sort=pickupDay");
        Assert.Equal(["Monday", "Tuesday", "Tuesday", null], sorted.Items.Select(x => x.PickupDay));

        Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.GetAsync($"/api/customers?estateId={s.Estate}&pickupDay=Sunday")).StatusCode);
    }
}
