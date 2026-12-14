using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.60 — ключ за един компютър, онлайн заявка/проверка (подменен сървър), отнемане.</summary>
public class ActivationTests
{
    static readonly DateOnly Today = new(2026, 12, 14);
    const string Url = "https://example.supabase.co";
    const string Anon = "anon-key";

    static (ECDsa Key, string Pub) Pair()
    {
        var (pem, pub) = LicenseKey.NewKeyPair();
        var k = ECDsa.Create();
        k.ImportFromPem(pem);
        return (k, pub);
    }

    /// <summary>Подменен сървър: връща подадения отговор и помни заявките.</summary>
    sealed class FakeServer : HttpMessageHandler
    {
        public Func<string, string, (HttpStatusCode, string)> Reply = (_, _) => (HttpStatusCode.OK, "[]");
        public List<(string Path, string Body, string? ApiKey)> Calls { get; } = new();
        public List<string?> Bearers { get; } = new();
        public bool Throw;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Throw) throw new HttpRequestException("offline");
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            request.Headers.TryGetValues("apikey", out var keys);
            Calls.Add((request.RequestUri!.AbsolutePath, body, keys?.FirstOrDefault()));
            Bearers.Add(request.Headers.Authorization?.Parameter);
            var (code, json) = Reply(request.RequestUri.AbsolutePath, body);
            return new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    static string TempDir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "radocad-act-" + Guid.NewGuid().ToString("N"))).FullName;

    static string Row(string status, string? key = null, string note = "")
        => JsonSerializer.Serialize(new[] { new Dictionary<string, string?> { ["status"] = status, ["license_key"] = key, ["note"] = note } });

    [Fact]
    public void MachineId_IsStableHashedAndValid()
    {
        var a = Activation.MachineFrom("4c4c4544-0042-3510-8051-b4c04f4b3732");
        Assert.Equal(a, Activation.MachineFrom(" 4C4C4544-0042-3510-8051-B4C04F4B3732 "));
        Assert.NotEqual(a, Activation.MachineFrom("other"));
        Assert.True(LicenseKey.IsMachine(a));
        Assert.DoesNotContain("4c4c4544", a);
    }

    [Fact]
    public void MachineBoundKey_OnlyOnThatComputer()
    {
        var (k, pub) = Pair();
        var m = Activation.MachineFrom("pc-1");
        var lic = LicenseKey.Sign(new LicenseInfo("Фирма", Today, null, "*", "1", m), k);
        var ok = LicenseKey.Verify(lic, pub, "0.60.0", Today, m);
        Assert.True(ok.Ok);
        Assert.Equal(m, ok.Info!.Machine);
        Assert.Equal(LicenseStatus.WrongMachine, LicenseKey.Verify(lic, pub, "0.60.0", Today, Activation.MachineFrom("pc-2")).Status);
        Assert.Equal(LicenseStatus.WrongMachine, LicenseKey.Verify(lic, pub, "0.60.0", Today, null).Status);
        // ключ без компютър важи навсякъде
        var any = LicenseKey.Sign(new LicenseInfo("Фирма", Today, null, "*", "2"), k);
        Assert.True(LicenseKey.Verify(any, pub, "0.60.0", Today, m).Ok);
        Assert.Throws<ArgumentException>(() => LicenseKey.Sign(new LicenseInfo("Фирма", Today, null, "*", "3", "xyz"), k));
    }

    [Fact]
    public async Task Request_SendsRpcWithAnonKey_AndReturnsState()
    {
        var srv = new FakeServer { Reply = (_, _) => (HttpStatusCode.OK, "\"0b8f6c2e-2d6b-4f43-9c0a-6f1e7a1b2c3d\"") };
        var form = new ActivationRequestForm { Company = "  Моллови 2005 ООД ", Contact = "0888 000 000" };
        var (r, st) = await Activation.RequestAsync(Url, Anon, form, Activation.MachineFrom("pc"), "0.60.0", srv);
        Assert.Equal(ActivationResult.Sent, r);
        Assert.Equal("0b8f6c2e-2d6b-4f43-9c0a-6f1e7a1b2c3d", st!.Id);
        Assert.Equal(64, st.Secret.Length);
        Assert.Equal("Моллови 2005 ООД", st.Company);
        var call = Assert.Single(srv.Calls);
        Assert.Equal("/rest/v1/rpc/request_activation", call.Path);
        Assert.Equal(Anon, call.ApiKey);
        Assert.Contains("\"p_secret\":\"" + st.Secret + "\"", call.Body);
        Assert.Contains("Моллови", JsonDocument.Parse(call.Body).RootElement.GetProperty("p_company").GetString());
    }

    [Fact]
    public async Task Keys_NewPublishableOnlyInApikey_LegacyJwtAlsoBearer()
    {
        var form = new ActivationRequestForm { Company = "Фирма" };
        var srv = new FakeServer { Reply = (_, _) => (HttpStatusCode.OK, "\"0b8f6c2e-2d6b-4f43-9c0a-6f1e7a1b2c3d\"") };
        await Activation.RequestAsync(Url, "sb_publishable_abc", form, "m", "0.60.0", srv);
        await Activation.RequestAsync(Url, "eyJhbGciOi.x.y", form, "m", "0.60.0", srv);
        Assert.Equal("sb_publishable_abc", srv.Calls[0].ApiKey);
        Assert.Null(srv.Bearers[0]);
        Assert.Equal("eyJhbGciOi.x.y", srv.Bearers[1]);
    }

    [Fact]
    public async Task Request_NotConfigured_Offline_ServerError()
    {
        var form = new ActivationRequestForm { Company = "Фирма" };
        Assert.Equal(ActivationResult.NotConfigured, (await Activation.RequestAsync("", "", form, "m", "0.60.0")).Result);
        Assert.Equal(ActivationResult.Failed, (await Activation.RequestAsync(Url, Anon, form, "m", "0.60.0", new FakeServer { Throw = true })).Result);
        Assert.Equal(ActivationResult.Failed, (await Activation.RequestAsync(Url, Anon, form, "m", "0.60.0", new FakeServer { Reply = (_, _) => (HttpStatusCode.BadRequest, "{}") })).Result);
        Assert.Equal(ActivationResult.Failed, (await Activation.RequestAsync(Url, Anon, form, "m", "0.60.0", new FakeServer { Reply = (_, _) => (HttpStatusCode.OK, "\"not-a-guid\"") })).Result);
        await Assert.ThrowsAsync<ArgumentException>(() => Activation.RequestAsync(Url, Anon, new ActivationRequestForm(), "m", "0.60.0", new FakeServer()));
    }

    [Fact]
    public async Task Sync_ApprovedSavesKey_RevokedMarks_ReapprovedClears()
    {
        var dir = TempDir();
        string keyPath = Path.Combine(dir, "license.key"), statePath = Path.Combine(dir, "activation.json");
        var (k, pub) = Pair();
        var m = Activation.MachineFrom("pc-1");
        var lic = LicenseKey.Sign(new LicenseInfo("Моллови 2005 ООД", Today, null, "0.99", "1", m), k);
        var st = new ActivationState { Id = Guid.NewGuid().ToString(), Secret = new string('a', 64), Company = "Моллови", RequestedUtc = DateTime.UtcNow };
        var srv = new FakeServer();

        srv.Reply = (_, _) => (HttpStatusCode.OK, Row("pending"));
        Assert.Equal(ActivationResult.Pending, await Activation.SyncAsync(Url, Anon, st, m, pub, "0.60.0", Today, keyPath, statePath, srv));
        Assert.Null(LicenseStore.Load(keyPath));

        srv.Reply = (_, _) => (HttpStatusCode.OK, Row("approved", lic));
        Assert.Equal(ActivationResult.Approved, await Activation.SyncAsync(Url, Anon, st, m, pub, "0.60.0", Today, keyPath, statePath, srv));
        Assert.Equal(lic, LicenseStore.Load(keyPath));
        Assert.True(LicenseStore.Check(LicenseStore.Load(keyPath), LicenseStore.IsRevoked(keyPath), pub, "0.60.0", Today, m).Ok);
        Assert.Equal("approved", ActivationState.Load(statePath)!.LastStatus);
        Assert.Contains("\"p_secret\":\"" + st.Secret + "\"", srv.Calls[^1].Body);

        srv.Reply = (_, _) => (HttpStatusCode.OK, Row("revoked", lic, "Неплатена фактура"));
        Assert.Equal(ActivationResult.Revoked, await Activation.SyncAsync(Url, Anon, st, m, pub, "0.60.0", Today, keyPath, statePath, srv));
        var c = LicenseStore.Check(LicenseStore.Load(keyPath), LicenseStore.IsRevoked(keyPath), pub, "0.60.0", Today, m);
        Assert.Equal(LicenseStatus.Revoked, c.Status);
        Assert.Contains("отнет", c.Text);
        Assert.Equal("Неплатена фактура", ActivationState.Load(statePath)!.Note);

        srv.Reply = (_, _) => (HttpStatusCode.OK, Row("approved", lic));
        Assert.Equal(ActivationResult.Approved, await Activation.SyncAsync(Url, Anon, st, m, pub, "0.60.0", Today, keyPath, statePath, srv));
        Assert.False(LicenseStore.IsRevoked(keyPath));
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task Sync_RejectsKeyForOtherComputerOrForged()
    {
        var dir = TempDir();
        string keyPath = Path.Combine(dir, "license.key"), statePath = Path.Combine(dir, "activation.json");
        var (k, pub) = Pair();
        var (other, _) = Pair();
        var m = Activation.MachineFrom("pc-1");
        var st = new ActivationState { Id = Guid.NewGuid().ToString(), Secret = new string('b', 64), RequestedUtc = DateTime.UtcNow };
        var srv = new FakeServer();

        var wrongPc = LicenseKey.Sign(new LicenseInfo("Фирма", Today, null, "*", "1", Activation.MachineFrom("pc-2")), k);
        srv.Reply = (_, _) => (HttpStatusCode.OK, Row("approved", wrongPc));
        Assert.Equal(ActivationResult.BadKey, await Activation.SyncAsync(Url, Anon, st, m, pub, "0.60.0", Today, keyPath, statePath, srv));

        var forged = LicenseKey.Sign(new LicenseInfo("Фирма", Today, null, "*", "1", m), other);
        srv.Reply = (_, _) => (HttpStatusCode.OK, Row("approved", forged));
        Assert.Equal(ActivationResult.BadKey, await Activation.SyncAsync(Url, Anon, st, m, pub, "0.60.0", Today, keyPath, statePath, srv));
        Assert.Null(LicenseStore.Load(keyPath));
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task Sync_OfflineOrUnknownChangesNothing()
    {
        var dir = TempDir();
        string keyPath = Path.Combine(dir, "license.key"), statePath = Path.Combine(dir, "activation.json");
        var st = new ActivationState { Id = Guid.NewGuid().ToString(), Secret = new string('c', 64), LastStatus = "approved" };
        LicenseStore.Save("RCAD1-KEEP", keyPath);
        Assert.Equal(ActivationResult.Failed, await Activation.SyncAsync(Url, Anon, st, "m", "pub", "0.60.0", Today, keyPath, statePath, new FakeServer { Throw = true }));
        Assert.Equal(ActivationResult.NoRequest, await Activation.SyncAsync(Url, Anon, st, "m", "pub", "0.60.0", Today, keyPath, statePath, new FakeServer()));
        Assert.Equal(ActivationResult.NoRequest, await Activation.SyncAsync(Url, Anon, null, "m", "pub", "0.60.0", Today, keyPath, statePath, new FakeServer()));
        Assert.Equal(ActivationResult.NotConfigured, await Activation.SyncAsync("", "", st, "m", "pub", "0.60.0", Today, keyPath, statePath));
        Assert.Equal("RCAD1-KEEP", LicenseStore.Load(keyPath));
        Assert.False(LicenseStore.IsRevoked(keyPath));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void State_SaveLoad_AndText()
    {
        var dir = TempDir();
        var p = Path.Combine(dir, "activation.json");
        Assert.Null(ActivationState.Load(p));
        new ActivationState { Id = "id", Secret = "s", Company = "Фирма", RequestedUtc = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc) }.Save(p);
        var st = ActivationState.Load(p)!;
        Assert.Equal("Фирма", st.Company);
        Assert.Contains("чака одобрение", st.Text);
        File.WriteAllText(p, "{ счупен");
        Assert.Null(ActivationState.Load(p));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void SetupSql_ClosesTableAndExposesOnlyTwoFunctions()
    {
        var sql = Activation.SetupSql;
        Assert.Contains("enable row level security", sql);
        Assert.Contains("revoke all on public.activations from anon, authenticated", sql);
        Assert.Contains("grant execute on function public.request_activation", sql);
        Assert.Contains("grant execute on function public.get_activation", sql);
        Assert.Contains("security definer", sql);
        // новите Supabase проекти не дават права на нова таблица — само генераторът (service_role) я чете и пише
        Assert.Contains("grant select, insert, update, delete on public.activations to service_role", sql);
        Assert.DoesNotContain("to anon, service_role", sql);
        Assert.Equal(3, sql.Split("grant ").Length - 1);
        Assert.DoesNotContain("on public.activations to anon", sql);
    }

    [Fact]
    public void Repo_HasNoServiceRoleKey()
    {
        Assert.DoesNotContain("service_role", ActivationConfig.AnonKey);
        // JWT на service_role съдържа "role":"service_role" в средата си (base64)
        var root = T.RepoRoot();
        var bad = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("c2VydmljZV" + "9yb2xl"))
            .ToList();
        Assert.Empty(bad);
    }
}
