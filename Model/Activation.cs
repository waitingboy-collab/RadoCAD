using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RadoCAD.Model;

/// <summary>Какво пише клиентът в заявката за активиране.</summary>
public class ActivationRequestForm
{
    [DisplayName("Фирма или име")] public string Company { get; set; } = "";
    [DisplayName("Телефон или имейл за връзка")] public string Contact { get; set; } = "";
}

/// <summary>Изпратена заявка — пази се в %AppData%\RadoCAD\activation.json.</summary>
public class ActivationState
{
    public string Id { get; set; } = "";
    public string Secret { get; set; } = "";
    public string Company { get; set; } = "";
    public DateTime RequestedUtc { get; set; }
    public string LastStatus { get; set; } = "pending";
    public string Note { get; set; } = "";

    public static string DefaultPath => Path.Combine(LicenseStore.Dir, "activation.json");

    public static ActivationState? Load(string? path = null)
    {
        try
        {
            var p = path ?? DefaultPath;
            if (!File.Exists(p)) return null;
            var s = JsonSerializer.Deserialize<ActivationState>(File.ReadAllText(p));
            return s is { Id.Length: > 0, Secret.Length: > 0 } ? s : null;
        }
        catch (Exception) { return null; }
    }

    public void Save(string? path = null)
    {
        var p = path ?? DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, JsonSerializer.Serialize(this));
    }

    /// <summary>Едноредово описание за „За програмата“.</summary>
    public string Text => LastStatus switch
    {
        "approved" => $"Активирано онлайн на {RequestedUtc.ToLocalTime():dd.MM.yyyy} ({Company}).",
        "rejected" => "Заявката за активиране е отказана." + (Note.Length > 0 ? " " + Note : ""),
        "revoked" => "Лицензът е отнет." + (Note.Length > 0 ? " " + Note : ""),
        _ => $"Заявка за активиране от {RequestedUtc.ToLocalTime():dd.MM.yyyy} — чака одобрение от автора.",
    };
}

public enum ActivationResult
{
    /// <summary>Тази версия няма адрес за активиране.</summary>
    NotConfigured,
    /// <summary>Заявката е изпратена.</summary>
    Sent,
    /// <summary>Чака одобрение.</summary>
    Pending,
    /// <summary>Одобрена — ключът е записан.</summary>
    Approved,
    Rejected,
    Revoked,
    /// <summary>Няма изпратена заявка (или сървърът не я познава).</summary>
    NoRequest,
    /// <summary>Няма връзка или сървърът не отговори — нищо не се променя.</summary>
    Failed,
    /// <summary>Сървърът върна ключ, който не минава проверката.</summary>
    BadKey,
}

/// <summary>
/// Етап 0.60 — дистанционно активиране през Supabase.
/// Програмата вика само две функции (RPC) с публичния anon ключ: request_activation (нова заявка) и
/// get_activation (състоянието на своята заявка — по номер и таен код, който знае само този компютър).
/// Таблицата не е достъпна директно; одобряването, отказът и отнемането стават само от генератора на автора.
/// Ключът, който сървърът връща, се проверява тук с публичния ключ и компютъра — сървърът не може да издаде фалшив.
/// </summary>
public static class Activation
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    public static bool Configured(string url, string anon) => !string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(anon);

    /// <summary>Идентификатор на компютъра от системния му номер: 16 шестнадесетични знака (SHA-256, без самия номер).</summary>
    public static string MachineFrom(string raw)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes("RadoCAD|" + raw.Trim().ToLowerInvariant()));
        return Convert.ToHexString(h, 0, 8).ToLowerInvariant();
    }

    /// <summary>
    /// Ключът винаги в "apikey". Стар JWT ключ (eyJ…) отива и в Authorization;
    /// новите sb_publishable_/sb_secret_ не са JWT и Supabase ги отхвърля там.
    /// </summary>
    public static void AddKey(HttpRequestMessage req, string key)
    {
        req.Headers.Add("apikey", key);
        if (key.StartsWith("eyJ", StringComparison.Ordinal))
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
    }

    static HttpRequestMessage Rpc(string url, string anon, string fn, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url.TrimEnd('/') + "/rest/v1/rpc/" + fn)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        AddKey(req, anon);
        req.Headers.Accept.ParseAdd("application/json");
        return req;
    }

    /// <summary>Изпраща заявка. При успех връща новото състояние (пази се от извикващия).</summary>
    public static async Task<(ActivationResult Result, ActivationState? State)> RequestAsync(
        string url, string anon, ActivationRequestForm form, string machine, string appVersion, HttpMessageHandler? handler = null)
    {
        if (!Configured(url, anon)) return (ActivationResult.NotConfigured, null);
        if (string.IsNullOrWhiteSpace(form.Company)) throw new ArgumentException("Попълнете фирма или име.");
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        try
        {
            using var http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = Timeout;
            using var req = Rpc(url, anon, "request_activation", new
            {
                p_company = form.Company.Trim(),
                p_contact = form.Contact.Trim(),
                p_machine = machine,
                p_secret = secret,
                p_app_version = appVersion,
            });
            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (ActivationResult.Failed, null);
            var id = JsonSerializer.Deserialize<string>(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (!Guid.TryParse(id, out _)) return (ActivationResult.Failed, null);
            return (ActivationResult.Sent, new ActivationState { Id = id!, Secret = secret, Company = form.Company.Trim(), RequestedUtc = DateTime.UtcNow });
        }
        catch (Exception) { return (ActivationResult.Failed, null); }
    }

    sealed class Row
    {
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("license_key")] public string? LicenseKey { get; set; }
        [JsonPropertyName("note")] public string? Note { get; set; }
    }

    /// <summary>
    /// Пита за състоянието на заявката и прилага отговора: одобрена → проверява и записва ключа; отнета → отбелязва
    /// лиценза като отнет; без връзка → не пипа нищо.
    /// </summary>
    public static async Task<ActivationResult> SyncAsync(
        string url, string anon, ActivationState? state, string machine, string publicSpki, string appVersion, DateOnly today,
        string? keyPath = null, string? statePath = null, HttpMessageHandler? handler = null)
    {
        if (!Configured(url, anon)) return ActivationResult.NotConfigured;
        if (state == null) return ActivationResult.NoRequest;
        Row? row;
        try
        {
            using var http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = Timeout;
            using var req = Rpc(url, anon, "get_activation", new { p_id = state.Id, p_secret = state.Secret });
            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return ActivationResult.Failed;
            var rows = JsonSerializer.Deserialize<List<Row>>(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            row = rows?.FirstOrDefault();
        }
        catch (Exception) { return ActivationResult.Failed; }

        if (row == null) return ActivationResult.NoRequest;
        state.Note = row.Note ?? "";
        switch (row.Status)
        {
            case "approved":
                var check = LicenseKey.Verify(row.LicenseKey, publicSpki, appVersion, today, machine);
                // одобреният ключ трябва да е истински и за този компютър; срок и версия се показват, но се записва
                if (check.Status is LicenseStatus.Invalid or LicenseStatus.Missing or LicenseStatus.NoPublicKey or LicenseStatus.WrongMachine)
                    return ActivationResult.BadKey;
                bool fresh = state.LastStatus != "approved" || LicenseStore.Load(keyPath) != row.LicenseKey!.Trim() || LicenseStore.IsRevoked(keyPath);
                if (fresh) LicenseStore.Save(row.LicenseKey!, keyPath);
                state.LastStatus = "approved";
                state.Save(statePath);
                return ActivationResult.Approved;
            case "revoked":
                LicenseStore.SetRevoked(true, keyPath);
                state.LastStatus = "revoked";
                state.Save(statePath);
                return ActivationResult.Revoked;
            case "rejected":
                state.LastStatus = "rejected";
                state.Save(statePath);
                return ActivationResult.Rejected;
            default:
                state.LastStatus = "pending";
                state.Save(statePath);
                return ActivationResult.Pending;
        }
    }

    /// <summary>
    /// SQL за Supabase (SQL Editor → Run, веднъж): таблицата и двете функции. Таблицата е затворена
    /// (RLS без правила) — клиентите имат достъп само до функциите; генераторът работи със service_role ключа.
    /// </summary>
    public const string SetupSql = """
        create extension if not exists pgcrypto with schema extensions;

        create table if not exists public.activations (
          id uuid primary key default gen_random_uuid(),
          created_at timestamptz not null default now(),
          updated_at timestamptz not null default now(),
          company text not null check (char_length(company) between 1 and 200),
          contact text not null default '' check (char_length(contact) <= 200),
          machine text not null check (machine ~ '^[0-9a-f]{16}$'),
          app_version text not null default '' check (char_length(app_version) <= 30),
          secret_hash text not null,
          status text not null default 'pending' check (status in ('pending','approved','rejected','revoked')),
          license_key text,
          note text not null default '' check (char_length(note) <= 500)
        );
        alter table public.activations enable row level security;
        revoke all on public.activations from anon, authenticated;
        grant select, insert, update, delete on public.activations to service_role;

        create or replace function public.request_activation(p_company text, p_contact text, p_machine text, p_secret text, p_app_version text)
        returns uuid language plpgsql security definer set search_path = public, extensions as $$
        declare v_id uuid;
        begin
          if char_length(coalesce(p_secret, '')) < 32 then raise exception 'bad secret'; end if;
          if (select count(*) from activations where machine = p_machine and status = 'pending') >= 3 then
            raise exception 'too many pending requests';
          end if;
          if (select count(*) from activations where created_at > now() - interval '1 hour') >= 50 then
            raise exception 'busy';
          end if;
          insert into activations(company, contact, machine, app_version, secret_hash)
          values (left(trim(p_company), 200), left(coalesce(trim(p_contact), ''), 200), p_machine,
                  left(coalesce(p_app_version, ''), 30), encode(digest(p_secret, 'sha256'), 'hex'))
          returning id into v_id;
          return v_id;
        end $$;

        create or replace function public.get_activation(p_id uuid, p_secret text)
        returns table(status text, license_key text, note text)
        language sql security definer set search_path = public, extensions as $$
          select a.status, a.license_key, a.note from activations a
          where a.id = p_id and a.secret_hash = encode(digest(p_secret, 'sha256'), 'hex');
        $$;

        revoke all on function public.request_activation(text, text, text, text, text) from public;
        revoke all on function public.get_activation(uuid, text) from public;
        grant execute on function public.request_activation(text, text, text, text, text) to anon;
        grant execute on function public.get_activation(uuid, text) to anon;
        """;
}
