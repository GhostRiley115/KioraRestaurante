using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KioraRestaurante.DTOs.Salao;
using KioraRestaurante.Models.Enums;
using KioraRestaurante.Models.Salao;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KioraRestaurante.Tests;

public class OperacaoItensSalaoTests
{
    [Fact]
    public async Task PreparoSemMotivoPreservaJsonEHashLegadosEReenvioDeIniciarEPronto()
    {
        foreach (var origem in new[] { "salao", "delivery" })
        {
            using var b = new BancoSalao();
            Guid? atendimento = null;
            if (origem == "salao") { atendimento = await b.Abrir(); await b.Adicionar(atendimento.Value, 1); }
            else { b.Db.Add(b.Delivery(true)); await b.Db.SaveChangesAsync(); }
            foreach (var acao in new[] { "iniciar", "pronto" })
            {
                var item = Assert.Single(await b.Cozinha.Fila(b.Cozinheiro.Id));
                var dto = new PreparoItemDTO { Origem = origem, Acao = acao, ItemSalaoId = item.ItemSalaoId,
                    ItemDeliveryId = item.ItemDeliveryId, Versao = item.Versao, ChaveSolicitacao = Guid.NewGuid() };
                var legado = new PreparoLegado { Origem = dto.Origem, Acao = dto.Acao, ItemSalaoId = dto.ItemSalaoId,
                    ItemDeliveryId = dto.ItemDeliveryId, Versao = dto.Versao, ChaveSolicitacao = dto.ChaveSolicitacao };
                var jsonLegado = JsonSerializer.Serialize(legado, legado.GetType());
                Assert.Equal(jsonLegado, JsonSerializer.Serialize(dto, dto.GetType()));
                var hashLegado = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(jsonLegado)));
                await b.Cozinha.Atualizar(b.Cozinheiro.Id, dto);
                Assert.Equal(hashLegado, (await b.Db.MovimentosSalao.AsNoTracking().SingleAsync(m => m.Id == dto.ChaveSolicitacao)).DadosHash);
                var estado = await Estado(); var movimentos = await b.Db.MovimentosSalao.CountAsync();
                var avisos = await b.Db.Notificacoes.CountAsync();
                b.Relogio.Agora = b.Relogio.Agora.AddMinutes(2);
                // O item já avançou e mudou de versão; a chave antiga ainda precisa reconhecer o comando confirmado.
                await b.Cozinha.Atualizar(b.Cozinheiro.Id, dto);
                Assert.Equal(estado, await Estado()); Assert.Equal(movimentos, await b.Db.MovimentosSalao.CountAsync());
                Assert.Equal(avisos, await b.Db.Notificacoes.CountAsync());
            }
            async Task<string> Estado() => atendimento.HasValue
                ? JsonSerializer.Serialize(await b.Detalhe(atendimento.Value))
                : JsonSerializer.Serialize(await b.Db.ItensPedido.AsNoTracking().Select(i => new
                { i.SituacaoPreparo, i.VersaoPreparo, i.IniciadoEmUtc, i.ProntoEmUtc, i.Pedido.Versao, i.Pedido.StatusPedido }).SingleAsync());
        }
        var retomada = new PreparoItemDTO { Origem = "salao", Acao = "retomar", Motivo = "Conferir o caldo" };
        Assert.Equal(retomada.Motivo, JsonSerializer.SerializeToElement(retomada).GetProperty("Motivo").GetString());
    }

    // Replica a forma e a ordem do DTO anterior, incluindo os campos herdados que participam do hash.
    private sealed class PreparoLegado : ComandoSalaoDTO
    {
        public string Origem { get; set; } = "";
        public Guid? ItemSalaoId { get; set; }
        public int? ItemDeliveryId { get; set; }
        public string Acao { get; set; } = "";
    }

    [Fact]
    public async Task ChegadaRespeitaHorarioEGrupoContinuaVisivelParaGarcomAcomodar()
    {
        using var b = new BancoSalao();
        var reserva = await b.Reservas.Criar(new(b.Cliente.Id, null), new()
        {
            ChaveSolicitacao = Guid.NewGuid(), Nome = "Grupo agendado", Telefone = "11900000000",
            Pessoas = 2, Data = b.Horarios.Hoje, Horario = "12:20"
        }, false, default);
        await Assert.ThrowsAsync<ValidationException>(() => b.PortariaService.Chegada(b.Portaria.Id,
            new() { Codigo = reserva.Codigo, Versao = reserva.Versao, ChaveSolicitacao = Guid.NewGuid() }));
        b.Relogio.Agora = b.Relogio.Agora.AddMinutes(15);
        await b.PortariaService.Chegada(b.Portaria.Id,
            new() { Codigo = reserva.Codigo, Versao = reserva.Versao, ChaveSolicitacao = Guid.NewGuid() });
        var grupo = Assert.Single(await b.PortariaService.Grupos(b.OutroGarcom.Id));
        Assert.Equal(reserva.Codigo, grupo.Codigo); Assert.NotNull(grupo.ChegadaUtc); Assert.Null(grupo.MesaId);
        Assert.Empty(await b.Db.AtendimentosMesa.ToListAsync());
        var mesa = await b.Db.MesasRestaurante.SingleAsync(m => m.Id == 1);
        var id = await b.Comandas.Acomodar(b.Garcom.Id, new()
        {
            MesaId = mesa.Id, Versao = mesa.Versao, ReservaCodigo = grupo.Codigo, ChaveSolicitacao = Guid.NewGuid()
        });
        Assert.Equal(SituacaoAtendimento.Aberto, (await b.Detalhe(id)).Situacao);
        Assert.Empty(await b.PortariaService.Grupos(b.OutroGarcom.Id));
    }

    [Fact]
    public async Task GarconsColaboramSemAssumirCorrecaoFechamentoOuLiberacaoDaMesa()
    {
        using var b = new BancoSalao();
        var id = await b.Abrir();
        await b.Adicionar(id, 1);
        var comanda = await b.Consulta.Comanda(b.OutroGarcom.Id, id);
        Assert.Equal(b.Garcom.Id, comanda.GarcomId);
        var rodada = new AdicionarRodadaDTO
        {
            AtendimentoId = id, Versao = comanda.Versao, ChaveSolicitacao = Guid.NewGuid(),
            Itens = [new() { ProdutoId = b.Produto.Id, Quantidade = 1, Observacao = "Pouco molho" }]
        };
        await b.Comandas.Adicionar(b.OutroGarcom.Id, rodada);
        await b.Comandas.Adicionar(b.OutroGarcom.Id, rodada);
        comanda = await b.Detalhe(id);
        Assert.Equal(2, comanda.Itens.Count);
        Assert.Equal(b.Garcom.Id, comanda.GarcomId);
        Assert.Equal(b.OutroGarcom.Id, (await b.Db.MovimentosSalao.SingleAsync(m => m.Id == rodada.ChaveSolicitacao)).UsuarioId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Comandas.Corrigir(b.OutroGarcom.Id,
            new() { AtendimentoId = id, Versao = comanda.Versao, ItemId = comanda.Itens[0].Id,
                Quantidade = 0, Motivo = "Item incorreto", ChaveSolicitacao = Guid.NewGuid() }));

        await b.PrepararItem(id);
        await b.PrepararItem(id);
        foreach (var item in (await b.Detalhe(id)).Itens)
        {
            comanda = await b.Consulta.Comanda(b.OutroGarcom.Id, id);
            await b.Comandas.Entregar(b.OutroGarcom.Id, new()
            { AtendimentoId = id, Versao = comanda.Versao, ItemId = item.Id, ChaveSolicitacao = Guid.NewGuid() });
        }
        comanda = await b.Detalhe(id);
        var fechar = new FecharComandaDTO { AtendimentoId = id, Versao = comanda.Versao,
            PagamentoExternoConferido = true, Pagamentos = [new() { Valor = 40 }], ChaveSolicitacao = Guid.NewGuid() };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Comandas.Fechar(b.OutroGarcom.Id, fechar));
        await b.Comandas.Fechar(b.Garcom.Id, fechar);
        comanda = await b.Detalhe(id);
        var liberar = new ComandaComandoDTO { AtendimentoId = id, Versao = comanda.Versao, ChaveSolicitacao = Guid.NewGuid() };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Comandas.Liberar(b.OutroGarcom.Id, liberar));
        await b.Comandas.Liberar(b.Garcom.Id, liberar);
        Assert.Equal(SituacaoAtendimento.Encerrado, (await b.Consulta.Comanda(b.OutroGarcom.Id, id)).Situacao);
    }

    [Fact]
    public async Task GarcomDesativadoNaoConsultaIncluiOuEntregaItensDeOutraMesa()
    {
        using var b = new BancoSalao(); var id = await b.Abrir(); await b.Adicionar(id, 1); await b.PrepararItem(id);
        var comanda = await b.Detalhe(id);
        await b.Db.Usuarios.Where(u => u.Id == b.OutroGarcom.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Ativo, false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Consulta.Comanda(b.OutroGarcom.Id, id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Comandas.Adicionar(b.OutroGarcom.Id,
            new() { AtendimentoId = id, Versao = comanda.Versao, ChaveSolicitacao = Guid.NewGuid(),
                Itens = [new() { ProdutoId = b.Produto.Id, Quantidade = 1 }] }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Comandas.Entregar(b.OutroGarcom.Id,
            new() { AtendimentoId = id, Versao = comanda.Versao, ItemId = comanda.Itens[0].Id, ChaveSolicitacao = Guid.NewGuid() }));
        Assert.Equal(SituacaoPreparo.Pronto, (await b.Detalhe(id)).Itens[0].Situacao);
    }

    [Fact]
    public async Task RetiradasUsamEstadoDoItemESomemAoEntregarCancelarOuRetomar()
    {
        using var b = new BancoSalao(); var id = await b.Abrir();
        for (var i = 0; i < 3; i++) { await b.Adicionar(id, 1, "Sem cebola"); await b.PrepararItem(id); }
        b.Db.Add(b.Delivery(true)); await b.Db.SaveChangesAsync();
        var retiradas = await b.Consulta.Retiradas(b.OutroGarcom.Id);
        Assert.Equal(3, retiradas.Count);
        Assert.All(retiradas, i =>
        {
            Assert.Equal(id, i.AtendimentoId); Assert.Equal(1, i.MesaId); Assert.Equal("Sem cebola", i.Observacao);
            Assert.Equal(SituacaoPreparo.Pronto, i.Situacao); Assert.NotEqual(Guid.Empty, i.VersaoItem);
            Assert.NotEqual(Guid.Empty, i.VersaoAtendimento); Assert.Equal(DateTimeKind.Utc, i.EnviadoEmUtc.Kind);
            Assert.NotNull(i.ProntoEmUtc); Assert.False(i.PodeRetomarPreparo);
        });
        var comanda = await b.Detalhe(id);
        await b.Comandas.Entregar(b.OutroGarcom.Id, new() { AtendimentoId = id, Versao = comanda.Versao,
            ItemId = retiradas[0].ItemId, ChaveSolicitacao = Guid.NewGuid() });
        comanda = await b.Detalhe(id);
        await b.Comandas.Corrigir(b.Gerente.Id, new() { AtendimentoId = id, Versao = comanda.Versao,
            ItemId = retiradas[1].ItemId, Quantidade = 0, Motivo = "Pedido cancelado", ChaveSolicitacao = Guid.NewGuid() });
        await b.Cozinha.Atualizar(b.Cozinheiro.Id, new() { Origem = "salao", Acao = "retomar",
            ItemSalaoId = retiradas[2].ItemId, Versao = retiradas[2].VersaoItem,
            Motivo = "Precisa finalizar o molho", ChaveSolicitacao = Guid.NewGuid() });
        Assert.Empty(await b.Consulta.Retiradas(b.Garcom.Id));
        var historico = await b.Consulta.HistoricoItens(b.Garcom.Id, b.Horarios.Hoje, null, "entregas");
        Assert.Equal(retiradas[0].ItemId, Assert.Single(historico.Itens).ItemId);
        var cozinha = await b.Consulta.HistoricoItens(b.Cozinheiro.Id, b.Horarios.Hoje, null, "cozinha");
        Assert.Equal(retiradas[0].ItemId, Assert.Single(cozinha.Itens).ItemId);
    }

    [Fact]
    public async Task RetomarExigeVersaoRegistraAutorEMotivoEReenvioNaoDuplicaHistorico()
    {
        using var b = new BancoSalao(); var id = await b.Abrir(); await b.Adicionar(id, 2); await b.PrepararItem(id);
        var item = await b.Db.ItensComanda.AsNoTracking().SingleAsync(); var inicio = item.IniciadoEmUtc;
        var historicoAntes = await b.Db.MovimentosSalao.CountAsync();
        var dto = new PreparoItemDTO { Origem = "salao", Acao = "retomar", ItemSalaoId = item.Id,
            Versao = item.Versao, ChaveSolicitacao = Guid.NewGuid(), Motivo = "Molho ainda frio" };
        var anterior = (await b.Detalhe(id)).Versao;
        await b.Cozinha.Atualizar(b.Cozinheiro.Id, dto); await b.Cozinha.Atualizar(b.Cozinheiro.Id, dto);
        item = await b.Db.ItensComanda.AsNoTracking().SingleAsync();
        Assert.Equal(SituacaoPreparo.EmPreparo, item.Situacao); Assert.Null(item.ProntoEmUtc);
        Assert.Equal(inicio, item.IniciadoEmUtc); Assert.Equal(2, item.Quantidade); Assert.Equal(20, item.PrecoUnitario);
        Assert.NotEqual(dto.Versao, item.Versao); Assert.NotEqual(anterior, (await b.Detalhe(id)).Versao);
        Assert.Equal(historicoAntes + 1, await b.Db.MovimentosSalao.CountAsync());
        var movimento = await b.Db.MovimentosSalao.SingleAsync(m => m.Id == dto.ChaveSolicitacao);
        Assert.Equal(b.Cozinheiro.Id, movimento.UsuarioId); Assert.Equal(b.Cozinheiro.Nome, movimento.Responsavel);
        Assert.Contains(dto.Motivo, movimento.Descricao);
        await Assert.ThrowsAsync<ValidationException>(() => b.Cozinha.Atualizar(b.Cozinheiro.Id,
            new() { Origem = "salao", Acao = "retomar", ItemSalaoId = item.Id,
                Versao = dto.Versao, ChaveSolicitacao = Guid.NewGuid(), Motivo = "Outra tentativa antiga" }));
        b.Relogio.Agora = b.Relogio.Agora.AddMinutes(4);
        await b.Cozinha.Atualizar(b.Cozinheiro.Id, new() { Origem = "salao", Acao = "pronto", ItemSalaoId = item.Id,
            Versao = item.Versao, ChaveSolicitacao = Guid.NewGuid() });
        Assert.Single(await b.Consulta.Retiradas(b.OutroGarcom.Id));
        Assert.Equal(2, await b.Db.Notificacoes.CountAsync(n => n.Tipo == KioraRestaurante.Models.Notificacoes.TipoNotificacao.ItemSalaoPronto));
    }

    [Theory]
    [InlineData(SituacaoPreparo.NaFila, SituacaoAtendimento.Aberto)]
    [InlineData(SituacaoPreparo.EmPreparo, SituacaoAtendimento.Aberto)]
    [InlineData(SituacaoPreparo.Entregue, SituacaoAtendimento.Aberto)]
    [InlineData(SituacaoPreparo.Cancelado, SituacaoAtendimento.Aberto)]
    [InlineData(SituacaoPreparo.Pronto, SituacaoAtendimento.AguardandoLimpeza)]
    [InlineData(SituacaoPreparo.Pronto, SituacaoAtendimento.Encerrado)]
    public async Task RetomarNaoReabreItemOuAtendimentoQueNaoPermiteCorrecao(SituacaoPreparo situacao, SituacaoAtendimento atendimento)
    {
        using var b = new BancoSalao(); var id = await b.Abrir(); await b.Adicionar(id, 1);
        var item = await b.Db.ItensComanda.Include(i => i.Atendimento).SingleAsync();
        item.Situacao = situacao; item.Atendimento.Situacao = atendimento; await b.Db.SaveChangesAsync();
        var quantidadeMovimentos = await b.Db.MovimentosSalao.CountAsync();
        await Assert.ThrowsAsync<ValidationException>(() => b.Cozinha.Atualizar(b.Cozinheiro.Id,
            new() { Origem = "salao", Acao = "retomar", ItemSalaoId = item.Id, Versao = item.Versao,
                ChaveSolicitacao = Guid.NewGuid(), Motivo = "Conferência" }));
        Assert.Equal(situacao, (await b.Db.ItensComanda.AsNoTracking().SingleAsync()).Situacao);
        Assert.Equal(quantidadeMovimentos, await b.Db.MovimentosSalao.CountAsync());
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("   ")] [InlineData("longo")]
    public async Task RetomarRejeitaMotivoAusenteOuAcimaDe400Caracteres(string? motivo)
    {
        using var b = new BancoSalao(); var id = await b.Abrir(); await b.Adicionar(id, 1); await b.PrepararItem(id);
        var item = await b.Db.ItensComanda.AsNoTracking().SingleAsync();
        await Assert.ThrowsAsync<ValidationException>(() => b.Cozinha.Atualizar(b.Cozinheiro.Id,
            new() { Origem = "salao", Acao = "retomar", ItemSalaoId = item.Id, Versao = item.Versao,
                ChaveSolicitacao = Guid.NewGuid(), Motivo = motivo == "longo" ? new string('x', 401) : motivo }));
        Assert.Equal(SituacaoPreparo.Pronto, (await b.Db.ItensComanda.AsNoTracking().SingleAsync()).Situacao);
    }

    [Fact]
    public async Task RetomarNaoAlteraDelivery()
    {
        using var b = new BancoSalao(); var pedido = b.Delivery(true); b.Db.Add(pedido); await b.Db.SaveChangesAsync();
        var item = Assert.Single(await b.Cozinha.Fila(b.Cozinheiro.Id));
        await Assert.ThrowsAsync<ValidationException>(() => b.Cozinha.Atualizar(b.Cozinheiro.Id,
            new() { Origem = "delivery", Acao = "retomar", ItemDeliveryId = item.ItemDeliveryId,
                Versao = item.Versao, ChaveSolicitacao = Guid.NewGuid(), Motivo = "Conferir preparo" }));
        Assert.Equal(SituacaoPreparo.NaFila, (await b.Db.ItensPedido.AsNoTracking().SingleAsync()).SituacaoPreparo);
        Assert.Empty(await b.Db.MovimentosSalao.ToListAsync());
    }

    [Fact]
    public async Task HistoricosUsamDiaDeSaoPauloDataDaEtapaPaginacaoEMesaSemMisturarDelivery()
    {
        using var b = new BancoSalao(); var primeiro = await b.Abrir(); var segundo = await b.Abrir(2);
        var dia = new DateOnly(2026, 11, 6); var inicio = new DateTime(2026, 11, 6, 3, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 35; i++) Incluir(i < 20 ? primeiro : segundo, SituacaoPreparo.Entregue, inicio.AddMinutes(i), inicio.AddHours(1).AddMinutes(i));
        Incluir(primeiro, SituacaoPreparo.Pronto, inicio.AddHours(2), null);
        Incluir(segundo, SituacaoPreparo.Pronto, inicio.AddHours(2), null);
        Incluir(primeiro, SituacaoPreparo.Entregue, inicio.AddSeconds(-1), inicio.AddHours(1));
        Incluir(segundo, SituacaoPreparo.Entregue, inicio.AddHours(2), inicio.AddDays(1));
        Incluir(primeiro, SituacaoPreparo.Entregue, inicio.AddSeconds(-2), inicio.AddSeconds(-1));
        Incluir(primeiro, SituacaoPreparo.Cancelado, inicio.AddHours(2), null);
        var encerrado = await b.Db.AtendimentosMesa.SingleAsync(a => a.Id == segundo);
        encerrado.Situacao = SituacaoAtendimento.Encerrado; encerrado.FechadoEmUtc = inicio.AddHours(5); encerrado.MesaOcupadaId = null;
        b.Db.Add(b.Delivery(true)); await b.Db.SaveChangesAsync();
        var entregas = await b.Consulta.HistoricoItens(b.Garcom.Id, dia, null, "entregas");
        Assert.Equal(36, entregas.TotalItens); Assert.Equal(1, entregas.Pagina); Assert.Equal(2, entregas.TotalPaginas); Assert.Equal(30, entregas.Itens.Count);
        var pagina2 = await b.Consulta.HistoricoItens(b.Garcom.Id, dia, null, "entregas", 2);
        Assert.Equal(6, pagina2.Itens.Count); Assert.Empty(entregas.Itens.Select(i => i.ItemId).Intersect(pagina2.Itens.Select(i => i.ItemId)));
        Assert.All(entregas.Itens.Concat(pagina2.Itens), i =>
        { Assert.Equal(SituacaoPreparo.Entregue, i.Situacao); Assert.InRange(i.EntregueEmUtc!.Value, inicio, inicio.AddDays(1).AddTicks(-1)); Assert.False(i.PodeRetomarPreparo); });
        var cozinha = await b.Consulta.HistoricoItens(b.Cozinheiro.Id, dia, null, "cozinha");
        Assert.Equal(38, cozinha.TotalItens);
        var mesa2 = await b.Consulta.HistoricoItens(b.Cozinheiro.Id, dia, 2, "cozinha");
        Assert.Equal(17, mesa2.TotalItens); Assert.All(mesa2.Itens, i => { Assert.Equal(2, i.MesaId); Assert.False(i.PodeRetomarPreparo); });
        var mesa1 = await b.Consulta.HistoricoItens(b.Cozinheiro.Id, dia, 1, "cozinha");
        Assert.True(Assert.Single(mesa1.Itens, i => i.Situacao == SituacaoPreparo.Pronto).PodeRetomarPreparo);
        Assert.Single(await b.Consulta.Retiradas(b.OutroGarcom.Id));

        void Incluir(Guid atendimento, SituacaoPreparo estado, DateTime pronto, DateTime? entregue) => b.Db.ItensComanda.Add(new()
        {
            AtendimentoId = atendimento, ProdutoId = b.Produto.Id, NomeProduto = "Prato histórico", Quantidade = 1,
            PrecoUnitario = 20, Situacao = estado, EnviadoEmUtc = inicio.AddDays(-1), ProntoEmUtc = pronto, EntregueEmUtc = entregue
        });
    }

    [Theory]
    [InlineData(TipoUsuario.Cliente)] [InlineData(TipoUsuario.Administrador)] [InlineData(TipoUsuario.Gerente)]
    [InlineData(TipoUsuario.Garcom)] [InlineData(TipoUsuario.Portaria)] [InlineData(TipoUsuario.Cozinha)]
    public async Task ConsultasOperacionaisRespeitamCargoMesmoSemItens(TipoUsuario cargo)
    {
        using var b = new BancoSalao(); var usuario = b.Usuarios.First(u => u.Tipo == cargo);
        var gestor = cargo is TipoUsuario.Administrador or TipoUsuario.Gerente;
        if (gestor || cargo == TipoUsuario.Garcom) Assert.Empty(await b.Consulta.Retiradas(usuario.Id));
        else await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Consulta.Retiradas(usuario.Id));
        if (gestor || cargo == TipoUsuario.Garcom) Assert.Empty((await b.Consulta.HistoricoItens(usuario.Id, null, null, "entregas")).Itens);
        else await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Consulta.HistoricoItens(usuario.Id, null, null, "entregas"));
        if (gestor || cargo == TipoUsuario.Cozinha) Assert.Empty((await b.Consulta.HistoricoItens(usuario.Id, null, null, "cozinha")).Itens);
        else await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Consulta.HistoricoItens(usuario.Id, null, null, "cozinha"));
    }

    [Fact]
    public async Task OpcoesDeMesasRepresentamDiaInteiroMesmoForaDaPaginaOuComFiltroSemResultados()
    {
        using var b = new BancoSalao();
        var mesa1 = await b.Abrir(); var mesa2 = await b.Abrir(2);
        var nomes = await b.Db.AtendimentosMesa.ToDictionaryAsync(a => a.MesaId, a => a.NomeMesa);
        var agora = b.Relogio.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 32; i++) b.Db.ItensComanda.Add(new()
        {
            AtendimentoId = i < 31 ? mesa1 : mesa2, ProdutoId = b.Produto.Id, NomeProduto = "Prato",
            Quantidade = 1, PrecoUnitario = 20, Situacao = SituacaoPreparo.Entregue,
            EnviadoEmUtc = agora.AddHours(-2), ProntoEmUtc = agora.AddHours(-1), EntregueEmUtc = agora.AddMinutes(-i)
        });
        await b.Db.SaveChangesAsync();
        var pagina = await b.Consulta.HistoricoItens(b.Garcom.Id, b.Horarios.Hoje, null, "entregas");
        Assert.Equal(30, pagina.Itens.Count); Assert.All(pagina.Itens, i => Assert.Equal(1, i.MesaId));
        Assert.Equal(new[] { 1, 2 }, pagina.Mesas!.Select(m => m.Id));
        Assert.Equal(nomes[2], Assert.Single(pagina.Mesas!, m => m.Id == 2).Nome);
        var segunda = await b.Consulta.HistoricoItens(b.Garcom.Id, b.Horarios.Hoje, null, "entregas", 2);
        Assert.Equal(pagina.Mesas, segunda.Mesas);
        var filtro = await b.Consulta.HistoricoItens(b.Garcom.Id, b.Horarios.Hoje, 2, "entregas");
        Assert.Equal(2, Assert.Single(filtro.Itens).MesaId); Assert.Equal(pagina.Mesas, filtro.Mesas);
        var vazio = await b.Consulta.HistoricoItens(b.Garcom.Id, b.Horarios.Hoje, int.MaxValue, "entregas");
        Assert.Empty(vazio.Itens); Assert.Equal(pagina.Mesas, vazio.Mesas);
        var outroDia = await b.Consulta.HistoricoItens(b.Garcom.Id, b.Horarios.Hoje.AddDays(-1), null, "entregas");
        Assert.Empty(outroDia.Itens); Assert.Empty(outroDia.Mesas!);
    }

    [Fact]
    public async Task HistoricoValidaDatasEMesaMasPermiteConsultar2020()
    {
        using var b = new BancoSalao();
        foreach (var dia in new[] { new DateOnly(2019, 12, 31), b.Horarios.Hoje.AddDays(1) })
            await Assert.ThrowsAsync<ValidationException>(() => b.Consulta.HistoricoItens(b.Gerente.Id, dia, null, "cozinha"));
        await Assert.ThrowsAsync<ValidationException>(() => b.Consulta.HistoricoItens(b.Gerente.Id, null, 0, "cozinha"));
        await Assert.ThrowsAsync<ValidationException>(() => b.Consulta.HistoricoItens(b.Gerente.Id, null, null, "invalido"));
        Assert.Empty((await b.Consulta.HistoricoItens(b.Gerente.Id, new DateOnly(2020, 1, 1), null, "cozinha")).Itens);
    }
}
