using Impostor.Api.Events;
using Impostor.Api.Events.Meeting;
using Impostor.Api.Events.Player;
using Impostor.Api.Games;
using Impostor.Api.Plugins;
using Microsoft.Extensions.Logging;

namespace MeuModAmongUs;

[ImpostorPlugin("com.davi.meumod")]
public class PluginPrincipal : PluginBase
{
    private readonly ILogger<PluginPrincipal> _logger;

    public PluginPrincipal(ILogger<PluginPrincipal> logger)
    {
        _logger = logger;
    }

    public override ValueTask EnableAsync()
    {
        _logger.LogInformation("Mod customizado em PT-BR carregado!");
        return default;
    }
}

public class EventosJogo : IEventListener
{
    // Libera até 100 jogadores quando a sala é criada
    [EventListener]
    public void QuandoCriarSala(IGameCreatedEvent e)
    {
        e.Game.Options.MaxPlayers = 100;
    }

    // Comandos no chat em português
    [EventListener]
    public async ValueTask QuandoEnviarMensagem(IPlayerChatEvent e)
    {
        var texto = e.Message.Trim().ToLower();

        if (texto == "/ajuda")
        {
            await e.ClientPlayer.Character!.SendChatAsync("Comandos do Servidor: /ajuda | /info");
        }
        else if (texto == "/info")
        {
            await e.ClientPlayer.Character!.SendChatAsync("Servidor Mod 100 Players ativo!");
        }
    }
}
