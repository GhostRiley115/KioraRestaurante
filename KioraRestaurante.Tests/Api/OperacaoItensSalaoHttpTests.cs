using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KioraRestaurante.Data;
using KioraRestaurante.Models.Enums;
using KioraRestaurante.Models.Notificacoes;
using KioraRestaurante.Models.Salao;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KioraRestaurante.Tests;

// Exercita contratos reais do aplicativo sem usar banco compartilhado ou notificações externas.
public class OperacaoItensSalaoHttpTests
{
    [Fact]
    public async Task RetiradasEHistoricosTemContratoCamelCasePermissoesEFiltrosDeData()
    {
        await using var b = await HostMobile.Criar(); var c = await Preparar(b); using var http = b.Cliente(false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/salao/retiradas")).StatusCode);
        foreach (var cargo in Enum.GetValues<TipoUsuario>())
        {
            http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(cargo));
            var entregas = cargo is TipoUsuario.Garcom or TipoUsuario.Gerente or TipoUsuario.Administrador;
            var cozinha = cargo is TipoUsuario.Cozinha or TipoUsuario.Gerente or TipoUsuario.Administrador;
            Assert.Equal(entregas ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await http.GetAsync("/api/salao/retiradas")).StatusCode);
            Assert.Equal(entregas ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
                (await http.GetAsync("/api/salao/historico-itens?dia=2026-11-17&uso=entregas")).StatusCode);
            Assert.Equal(cozinha ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
                (await http.GetAsync("/api/salao/historico-itens?dia=2026-11-17&uso=cozinha")).StatusCode);
        }
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Garcom));
        var fila = await http.GetFromJsonAsync<JsonElement>("/api/salao/retiradas");
        var item = Assert.Single(fila.EnumerateArray());
        Assert.Equal(c.ItemId, item.GetProperty("itemId").GetGuid()); Assert.Equal(c.AtendimentoId, item.GetProperty("atendimentoId").GetGuid());
        Assert.Equal(c.MesaId, item.GetProperty("mesaId").GetInt32()); Assert.Equal("Lámen", item.GetProperty("nome").GetString());
        Assert.Equal("Sem cebola", item.GetProperty("observacao").GetString()); Assert.Equal(2, item.GetProperty("quantidade").GetInt32());
        Assert.Equal((int)SituacaoPreparo.Pronto, item.GetProperty("situacao").GetInt32());
        Assert.Equal(c.VersaoItem, item.GetProperty("versaoItem").GetGuid()); Assert.Equal(c.VersaoAtendimento, item.GetProperty("versaoAtendimento").GetGuid());
        Assert.False(item.GetProperty("podeRetomarPreparo").GetBoolean()); Assert.Equal(JsonValueKind.Null, item.GetProperty("entregueEmUtc").ValueKind);
        Assert.EndsWith("Z", item.GetProperty("enviadoEmUtc").GetString()); Assert.EndsWith("Z", item.GetProperty("prontoEmUtc").GetString());

        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Cozinha));
        var historico = await http.GetFromJsonAsync<JsonElement>($"/api/salao/historico-itens?dia=2026-11-17&mesaId={c.MesaId}&uso=cozinha&pagina=1");
        Assert.Equal(1, historico.GetProperty("pagina").GetInt32()); Assert.Equal(1, historico.GetProperty("totalPaginas").GetInt32());
        Assert.Equal(1, historico.GetProperty("totalItens").GetInt32()); Assert.True(Assert.Single(historico.GetProperty("itens").EnumerateArray()).GetProperty("podeRetomarPreparo").GetBoolean());
        var mesa = Assert.Single(historico.GetProperty("mesas").EnumerateArray());
        Assert.Equal(c.MesaId, mesa.GetProperty("id").GetInt32()); Assert.False(string.IsNullOrWhiteSpace(mesa.GetProperty("nome").GetString()));
        foreach (var query in new[] { "dia=2019-12-31&uso=cozinha", "dia=2026-11-18&uso=cozinha", "mesaId=0&uso=cozinha", "uso=invalido" })
            Assert.Equal(HttpStatusCode.Conflict, (await http.GetAsync("/api/salao/historico-itens?" + query)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/salao/historico-itens?dia=nao-e-data&uso=cozinha")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/salao/historico-itens?dia=2020-01-01&uso=cozinha")).StatusCode);
        var vazio = await http.GetFromJsonAsync<JsonElement>("/api/salao/historico-itens?dia=2020-01-01&uso=cozinha");
        Assert.Empty(vazio.GetProperty("mesas").EnumerateArray());
    }

    [Fact]
    public async Task CozinhaRetomaSemDuplicarEOutroGarcomEntregaItemDaMesa()
    {
        await using var b = await HostMobile.Criar(); var c = await Preparar(b); using var http = b.Cliente(false);
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Cozinha));
        var dto = new { origem = "salao", acao = "retomar", itemSalaoId = c.ItemId, versao = c.VersaoItem,
            chaveSolicitacao = Guid.NewGuid(), motivo = "Finalizar o caldo" };
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/salao/cozinha/preparo", dto)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/salao/cozinha/preparo", dto)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync("/api/salao/cozinha/preparo",
            new { origem = "salao", acao = "retomar", itemSalaoId = c.ItemId, versao = c.VersaoItem, chaveSolicitacao = Guid.NewGuid(), motivo = "Versão antiga" })).StatusCode);
        var historico = await http.GetFromJsonAsync<JsonElement>("/api/salao/historico-itens?dia=2026-11-17&uso=cozinha");
        Assert.Empty(historico.GetProperty("itens").EnumerateArray());
        var emPreparo = Assert.Single((await http.GetFromJsonAsync<JsonElement>("/api/salao/cozinha?origem=salao")).EnumerateArray());
        Assert.Equal((int)SituacaoPreparo.EmPreparo, emPreparo.GetProperty("situacao").GetInt32());
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Garcom));
        Assert.Empty((await http.GetFromJsonAsync<JsonElement>("/api/salao/retiradas")).EnumerateArray());
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Cozinha));
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/salao/cozinha/preparo",
            new { origem = "salao", acao = "pronto", itemSalaoId = c.ItemId, versao = emPreparo.GetProperty("versao").GetGuid(), chaveSolicitacao = Guid.NewGuid() })).StatusCode);
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Garcom));
        var pronto = Assert.Single((await http.GetFromJsonAsync<JsonElement>("/api/salao/retiradas")).EnumerateArray());
        var comanda = await http.GetFromJsonAsync<JsonElement>($"/api/salao/comandas/{c.AtendimentoId}");
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/salao/itens/entregar",
            new { atendimentoId = c.AtendimentoId, itemId = c.ItemId, versao = comanda.GetProperty("versao").GetGuid(), chaveSolicitacao = Guid.NewGuid() })).StatusCode);
        Assert.Empty((await http.GetFromJsonAsync<JsonElement>("/api/salao/retiradas")).EnumerateArray());
        var entregas = await http.GetFromJsonAsync<JsonElement>("/api/salao/historico-itens?dia=2026-11-17&uso=entregas");
        Assert.Equal(c.ItemId, Assert.Single(entregas.GetProperty("itens").EnumerateArray()).GetProperty("itemId").GetGuid());
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Gerente));
        var notificacao = await http.GetFromJsonAsync<JsonElement>($"/api/equipe/notificacoes/{c.AvisoId}");
        Assert.Equal("ItemSalaoPronto", notificacao.GetProperty("tipo").GetString());
        var lista = await http.GetFromJsonAsync<JsonElement>("/api/equipe/notificacoes");
        Assert.All(lista.GetProperty("itens").EnumerateArray(), n => Assert.Equal("ItemSalaoPronto", n.GetProperty("tipo").GetString()));
        await using var scope = b.App.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(3, await db.MovimentosSalao.CountAsync()); Assert.Empty(await db.Pedidos.ToListAsync()); Assert.Empty(await db.PagamentosOnline.ToListAsync());
    }

    [Fact]
    public async Task RetomarViaApiRecusaMotivoInvalidoECargoDeGarcom()
    {
        await using var b = await HostMobile.Criar(); var c = await Preparar(b); using var http = b.Cliente(false);
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Cozinha));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/salao/cozinha/preparo",
            new { origem = "salao", acao = "retomar", itemSalaoId = c.ItemId, versao = c.VersaoItem, chaveSolicitacao = Guid.NewGuid(), motivo = new string('x', 401) })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync("/api/salao/cozinha/preparo",
            new { origem = "salao", acao = "retomar", itemSalaoId = c.ItemId, versao = c.VersaoItem, chaveSolicitacao = Guid.NewGuid() })).StatusCode);
        http.DefaultRequestHeaders.Authorization = new("Bearer", b.Token(TipoUsuario.Garcom));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync("/api/salao/cozinha/preparo",
            new { origem = "salao", acao = "retomar", itemSalaoId = c.ItemId, versao = c.VersaoItem, chaveSolicitacao = Guid.NewGuid(), motivo = "Conferir caldo" })).StatusCode);
        Assert.Single((await http.GetFromJsonAsync<JsonElement>("/api/salao/retiradas")).EnumerateArray());
    }

    private sealed record Cenario(Guid AtendimentoId, Guid ItemId, Guid VersaoItem, Guid VersaoAtendimento, int MesaId, Guid AvisoId);
    private static async Task<Cenario> Preparar(HostMobile b)
    {
        await using var scope = b.App.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gerente = await db.Usuarios.SingleAsync(u => u.Tipo == TipoUsuario.Gerente); var mesa = await db.MesasRestaurante.OrderBy(m => m.Id).FirstAsync();
        var produto = await db.Produtos.SingleAsync(); var agora = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var atendimento = new AtendimentoMesa { MesaId = mesa.Id, MesaOcupadaId = mesa.Id, NomeMesa = mesa.Nome, GarcomId = gerente.Id,
            NomeGrupo = "Grupo de teste", Pessoas = 2, AbertoEmUtc = agora.AddMinutes(-20) };
        var item = new ItemComanda { Atendimento = atendimento, ProdutoId = produto.Id, NomeProduto = produto.Nome, Quantidade = 2,
            PrecoUnitario = 20, Observacao = "Sem cebola", Situacao = SituacaoPreparo.Pronto,
            EnviadoEmUtc = agora.AddMinutes(-10), IniciadoEmUtc = agora.AddMinutes(-5), ProntoEmUtc = agora };
        var notificacao = new Notificacao { Titulo = "Aviso de teste", Mensagem = "Item pronto", Tipo = TipoNotificacao.ItemSalaoPronto,
            Publico = PublicoNotificacao.Funcionario, Atendimento = atendimento, CriadaEmUtc = agora };
        db.Add(item); db.NotificacoesUsuarios.Add(new() { Notificacao = notificacao, UsuarioId = gerente.Id }); await db.SaveChangesAsync();
        return new(atendimento.Id, item.Id, item.Versao, atendimento.Versao, mesa.Id, notificacao.Id);
    }
}
