using System.Collections.Concurrent;
using System.Numerics;
using Impostor.Api.Events;
using Impostor.Api.Events.Managers;
using Impostor.Api.Events.Meeting;
using Impostor.Api.Events.Player;
using Impostor.Api.Games;
using Impostor.Api.Innersloth;
using Impostor.Api.Innersloth.Customization;
using Impostor.Api.Net.Inner.Objects;
using Impostor.Api.Plugins;

namespace MeuModAmongUs;

[ImpostorPlugin("com.davi.meumod")]
public class PluginPrincipal : PluginBase
{
    private readonly IEventManager _em;
    private IDisposable? _unreg;
    public PluginPrincipal(IEventManager em) => _em = em;
    public override ValueTask EnableAsync() { _unreg = _em.RegisterListener(new Jogo()); return default; }
    public override ValueTask DisableAsync() { _unreg?.Dispose(); return default; }
}

public class Sala
{
    public ConcurrentDictionary<byte, string> Papeis = new();
    public ConcurrentDictionary<byte, (IInnerPlayerControl v, Vector2 pos, DateTime t)> Corpos = new();
    public byte? MedicoCorpoId;
    public int Revives = 2;
    public DateTime? CuraInicio;
    public CancellationTokenSource? CronoCts;
    public bool Reuniao1;
}

public class Jogo : IEventListener
{
    private readonly ConcurrentDictionary<string, Sala> _salas = new();
    private Sala Get(IGame g) => _salas.GetOrAdd(g.Code.Code, _ => new Sala());

    [EventListener]
    public void Criar(IGameCreatedEvent e) => e.Game.Options.MaxPlayers = 100;

    [EventListener]
    public async ValueTask EntrouNaSala(IPlayerSpawnedEvent e)
    {
        if (e.Game.GameState != GameStates.NotStarted || e.ClientPlayer.Character == null) return;
        await Task.Delay(1200);
        await EnviarBoasVindas(e.ClientPlayer.Character);
    }

    private static ValueTask EnviarBoasVindas(IInnerPlayerControl p) => p.SendChatAsync(
        "╔══════════════════╗\n" +
        "     DEUSEFIEL | BR\n" +
        "╚══════════════════╝\n" +
        "🎭 FUNÇÕES (100 Players):\n" +
        "• Médico: Pega corpo (<25s) e cura 4s na MedBay (2x).\n" +
        "• Cronófago: Entra no Vent perto de alguém p/ relógio de 18s.\n" +
        "💬 COMANDOS:\n" +
        "/help | /myrole | /roles | /players | /settings\n" +
        "/color [cor] | /rename [nome]\n" +
        "ADM: /kick [ID] | /ban [ID] | Imp: /i [msg]"
    );

    [EventListener]
    public async ValueTask Iniciar(IGameStartedEvent e)
    {
        var s = new Sala(); _salas.TryAdd(e.Game.Code.Code, s);
        _salas.AddOrUpdate(e.Game.Code.Code, s, (_, _) => s);
        var ps = e.Game.Players.Where(p => p.Character != null).Select(p => p.Character!).ToList();
        var imps = ps.Where(p => p.PlayerInfo.IsImpostor).ToList();
        var trips = ps.Where(p => !p.PlayerInfo.IsImpostor).ToList();
        var rng = new Random();
        var crono = imps.Count > 0 ? imps.ElementAt(rng.Next(imps.Count)) : null;
        var med = trips.Count > 0 ? trips.ElementAt(rng.Next(trips.Count)) : null;
        foreach (var p in ps)
        {
            var papel = p == crono ? "Cronofago" : p == med ? "Medico" : p.PlayerInfo.IsImpostor ? "Impostor" : "Tripulante";
            s.Papeis.AddOrUpdate(p.PlayerId, papel, (_, _) => papel);
            await p.SendChatAsync($"[DEUSEFIEL | BR] Sua função: {papel}");
        }
    }

    [EventListener]
    public void Matar(IPlayerMurderEvent e)
    {
        if (e.Victim != null)
            Get(e.Game).Corpos.AddOrUpdate(e.Victim.PlayerId, (e.Victim, e.Victim.NetworkTransform.Position, DateTime.UtcNow), (_, _) => (e.Victim, e.Victim.NetworkTransform.Position, DateTime.UtcNow));
    }

    [EventListener]
    public async ValueTask Vent(IPlayerEnterVentEvent e)
    {
        var p = e.ClientPlayer.Character;
        var s = Get(e.Game);
        if (p == null || p.PlayerInfo.IsDead || s.Papeis.GetValueOrDefault(p.PlayerId) != "Cronofago" || s.CronoCts != null) return;
        var alvo = e.Game.Players.Select(x => x.Character).Where(c => c != null && !c.PlayerInfo.IsDead && !c.PlayerInfo.IsImpostor)
            .OrderBy(c => Vector2.Distance(p.NetworkTransform.Position, c!.NetworkTransform.Position)).FirstOrDefault();
        if (alvo == null || Vector2.Distance(p.NetworkTransform.Position, alvo.NetworkTransform.Position) > 3f) return;
        s.CronoCts = new CancellationTokenSource();
        await p.SendChatAsync($"[Cronófago] 18s em {alvo.PlayerInfo.PlayerName}!");
        _ = Task.Run(async () => { try { await Task.Delay(18000, s.CronoCts.Token); if (!alvo.PlayerInfo.IsDead && e.Game.GameState == GameStates.Started) await p.MurderPlayerAsync(alvo); } catch { } finally { s.CronoCts = null; } });
    }

    [EventListener]
    public async ValueTask Mover(IPlayerMovementEvent e)
    {
        var p = e.ClientPlayer.Character;
        var s = Get(e.Game);
        if (p == null || p.PlayerInfo.IsDead || s.Papeis.GetValueOrDefault(p.PlayerId) != "Medico" || s.Revives <= 0) return;
        var pos = p.NetworkTransform.Position;
        if (s.MedicoCorpoId == null)
        {
            foreach (var kv in s.Corpos)
                if ((DateTime.UtcNow - kv.Value.t).TotalSeconds <= 25 && Vector2.Distance(pos, kv.Value.pos) <= 1.5f)
                { s.MedicoCorpoId = kv.Key; await p.SendChatAsync("[Médico] Corpo pego! Leve à MedBay e fique parado 4s."); break; }
        }
        else if (Vector2.Distance(pos, new Vector2(-9f, -4f)) <= 3.2f)
        {
            if (s.CuraInicio == null) { s.CuraInicio = DateTime.UtcNow; await p.SendChatAsync("[Médico] Curando (4s)..."); }
            else if ((DateTime.UtcNow - s.CuraInicio.Value).TotalSeconds >= 4 && s.Corpos.TryRemove(s.MedicoCorpoId.Value, out var c))
            { await c.v.SendChatAsync("[Médico] Você foi salvo na MedBay!"); s.Revives--; s.MedicoCorpoId = null; s.CuraInicio = null; await p.SendChatAsync($"[Médico] Salvo! ({s.Revives}x)"); }
        }
        else s.CuraInicio = null;
    }

    [EventListener]
    public async ValueTask Reuniao(IMeetingStartedEvent e)
    {
        var s = Get(e.Game);
        s.MedicoCorpoId = null; s.CuraInicio = null; s.Corpos.Clear();
        s.CronoCts?.Cancel(); s.CronoCts = null;
        if (!s.Reuniao1)
        {
            s.Reuniao1 = true;
            foreach (var p in e.Game.Players.Where(x => x.Character?.PlayerInfo.IsImpostor == true))
                await p.Character!.SendChatAsync("Chat secreto /i [msg] liberado!");
        }
    }

    [EventListener]
    public async ValueTask Fim(IGameEndedEvent e)
    {
        if (!_salas.TryRemove(e.Game.Code.Code, out var s)) return;
        var msg = "=== DEUSEFIEL | BR ===\n" + string.Join("\n", e.Game.Players.Where(x => x.Character != null).Select(x => $"{x.Character!.PlayerInfo.PlayerName}: {s.Papeis.GetValueOrDefault(x.Character.PlayerId, "Tripulante")}"));
        foreach (var p in e.Game.Players.Where(x => x.Character != null)) await p.Character!.SendChatAsync(msg);
    }

    [EventListener]
    public async ValueTask Chat(IPlayerChatEvent e)
    {
        var p = e.ClientPlayer.Character;
        if (p == null || !e.Message.StartsWith("/")) return;
        e.IsCancelled = true;
        var sp = e.Message.Trim().Split(' ', 2);
        var cmd = sp.First().ToLower();
        var arg = sp.Length > 1 ? sp.Last().Trim() : "";
        var s = Get(e.Game);

        if (cmd == "/help") await EnviarBoasVindas(p);
        else if (cmd == "/myrole") await p.SendChatAsync($"Sua função: {s.Papeis.GetValueOrDefault(p.PlayerId, "Tripulante")}");
        else if (cmd == "/roles") await p.SendChatAsync("Médico: pega corpo (<25s), cura 4s na MedBay (2x).\nCronófago: entra no Vent perto de alguém p/ relógio de 18s.");
        else if (cmd == "/settings") await p.SendChatAsync("DEUSEFIEL | BR · Clássico · 100 Players · Médico 25s/4s · Crono 18s");
        else if (cmd == "/players") await p.SendChatAsync(string.Join("\n", e.Game.Players.Where(x => x.Character != null).Select(x => $"ID {x.Character!.PlayerId}: {x.Character.PlayerInfo.PlayerName}")));
        else if (cmd == "/rename" && arg != "") await p.SetNameAsync(arg);
        else if (cmd == "/color")
        {
            var cores = new Dictionary<string, ColorType> { { "vermelho", ColorType.Red }, { "azul", ColorType.Blue }, { "verde", ColorType.Green }, { "rosa", ColorType.Pink }, { "laranja", ColorType.Orange }, { "amarelo", ColorType.Yellow }, { "preto", ColorType.Black }, { "branco", ColorType.White }, { "roxo", ColorType.Purple }, { "marrom", ColorType.Brown }, { "ciano", ColorType.Cyan }, { "lima", ColorType.Lime } };
            if (cores.TryGetValue(arg.ToLower(), out var c)) await p.SetColorAsync(c);
            else await p.SendChatAsync("Cores: vermelho, azul, verde, rosa, laranja, amarelo, preto, branco, roxo, marrom, ciano, lima");
        }
        else if ((cmd == "/kick" || cmd == "/ban") && e.ClientPlayer.IsHost)
        {
            var alvo = byte.TryParse(arg, out var id) ? e.Game.Players.FirstOrDefault(x => x.Character?.PlayerId == id) : e.Game.Players.FirstOrDefault(x => x.Character?.PlayerInfo.PlayerName.Equals(arg, StringComparison.OrdinalIgnoreCase) == true);
            if (alvo != null && alvo != e.ClientPlayer) await alvo.KickAsync();
        }
        else if (cmd == "/i" && p.PlayerInfo.IsImpostor && s.Reuniao1 && arg != "")
        {
            foreach (var d in e.Game.Players.Where(x => x.Character != null && (x.Character.PlayerInfo.IsImpostor || x.Character.PlayerInfo.IsDead)))
                await d.Character!.SendChatAsync($"[IMP] {p.PlayerInfo.PlayerName}: {arg}");
        }
    }
}
