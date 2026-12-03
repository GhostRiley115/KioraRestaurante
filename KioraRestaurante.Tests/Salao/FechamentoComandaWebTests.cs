using System.Security.Claims;
using KioraRestaurante.Controllers;
using KioraRestaurante.DTOs.Salao;
using KioraRestaurante.Models.Salao;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KioraRestaurante.Tests;

public class FechamentoComandaWebTests
{
    private static RestauranteController Controller(BancoSalao banco)
    {
        var http=new DefaultHttpContext
        {
            User=new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier,banco.Garcom.Id.ToString())],"teste"))
        };
        return new(banco.Consulta,banco.Comandas,banco.PortariaService,banco.Cozinha,
            banco.Acesso,null!,banco.Horarios,null!)
        {
            ControllerContext=new(){HttpContext=http},
            TempData=new TempDataDictionary(http,new TempDataEmMemoria())
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecebimentoNuloRetornaMensagemSemFecharMesaNemLancarErro500(bool campoZeroAnterior)
    {
        using var banco=new BancoSalao();
        var id=await banco.Abrir();var comanda=await banco.Detalhe(id);
        var movimentosAntes=await banco.Db.MovimentosSalao.CountAsync();
        var dto=new FecharComandaDTO
        {
            AtendimentoId=id,Versao=comanda.Versao,ChaveSolicitacao=Guid.NewGuid(),
            PagamentoExternoConferido=true,Pagamentos=campoZeroAnterior?[new(){Valor=0},null!]:[null!]
        };
        var controller=Controller(banco);
        var resultado=Assert.IsType<RedirectToActionResult>(await controller.Fechar(dto));
        Assert.Equal("Comanda",resultado.ActionName);Assert.Equal(id,resultado.RouteValues!["id"]);
        Assert.Contains("lista não pode conter dados vazios",Assert.IsType<string>(controller.TempData["EquipeErro"]));
        var depois=await banco.Detalhe(id);
        Assert.Equal(SituacaoAtendimento.Aberto,depois.Situacao);Assert.Equal(comanda.Versao,depois.Versao);
        Assert.Empty(depois.Pagamentos);Assert.Equal(movimentosAntes,await banco.Db.MovimentosSalao.CountAsync());
    }

    [Fact]
    public async Task FechamentoWebConfereCentavosEReenvioSemDuplicarRecebimentosELiberaSomenteDepois()
    {
        using var banco=new BancoSalao();
        banco.Produto.Preco=12.35m;await banco.Db.SaveChangesAsync();
        var id=await banco.Abrir();await banco.Adicionar(id,3);await banco.PrepararItem(id);await banco.Entregar(id);
        var comanda=await banco.Detalhe(id);Assert.Equal(37.05m,comanda.Total);
        var dto=new FecharComandaDTO
        {
            AtendimentoId=id,Versao=comanda.Versao,ChaveSolicitacao=Guid.NewGuid(),PagamentoExternoConferido=true,
            Pagamentos=[new(){Meio=MeioPagamentoPresencial.Dinheiro,Valor=10m},
                new(){Meio=MeioPagamentoPresencial.Pix,Valor=12.35m},
                new(){Meio=MeioPagamentoPresencial.CartaoCredito,Valor=14.70m},new(){Valor=0m}]
        };
        var controller=Controller(banco);
        Assert.IsType<RedirectToActionResult>(await controller.Fechar(dto));
        Assert.Null(controller.TempData["EquipeErro"]);
        await Controller(banco).Fechar(dto);
        var fechada=await banco.Detalhe(id);
        Assert.Equal(SituacaoAtendimento.AguardandoLimpeza,fechada.Situacao);
        Assert.Equal(37.05m,fechada.Total);Assert.Equal(3,fechada.Pagamentos.Count);
        Assert.Equal(37.05m,fechada.Pagamentos.Sum(p=>p.Valor));
        Assert.Single(await banco.Db.MovimentosSalao.Where(m=>m.Acao=="fechar-comanda").ToListAsync());
        Assert.Equal("Aguardando limpeza",(await banco.Consulta.Mesas(banco.Portaria.Id)).Single(m=>m.Id==1).Situacao);

        var antiga=Controller(banco);
        await antiga.Liberar(new(){AtendimentoId=id,Versao=comanda.Versao,ChaveSolicitacao=Guid.NewGuid()});
        Assert.Contains("dados mudaram",Assert.IsType<string>(antiga.TempData["EquipeErro"]));
        Assert.Equal(SituacaoAtendimento.AguardandoLimpeza,(await banco.Detalhe(id)).Situacao);
        var liberar=new ComandaComandoDTO{AtendimentoId=id,Versao=fechada.Versao,ChaveSolicitacao=Guid.NewGuid()};
        await Controller(banco).Liberar(liberar);await Controller(banco).Liberar(liberar);
        Assert.Equal("Livre",(await banco.Consulta.Mesas(banco.Portaria.Id)).Single(m=>m.Id==1).Situacao);
        Assert.Single(await banco.Db.MovimentosSalao.Where(m=>m.Acao=="liberar-mesa").ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CamposWebDeValorZeroNaoCriamRecebimentoFalsoEmCortesiaOuMesaSemConsumo(bool comCortesia)
    {
        using var banco=new BancoSalao();var id=await banco.Abrir();
        if(comCortesia)
        {
            await banco.Adicionar(id,1);await banco.PrepararItem(id);await banco.Entregar(id);
            var antes=await banco.Detalhe(id);
            await banco.Comandas.Descontar(banco.Admin.Id,new(){AtendimentoId=id,Versao=antes.Versao,
                ChaveSolicitacao=Guid.NewGuid(),Tipo=TipoDescontoPresencial.Percentual,Valor=100,Motivo="Cortesia autorizada"});
        }
        var comanda=await banco.Detalhe(id);var controller=Controller(banco);
        await controller.Fechar(new(){AtendimentoId=id,Versao=comanda.Versao,ChaveSolicitacao=Guid.NewGuid(),
            PagamentoExternoConferido=true,Pagamentos=[new(){Valor=0},new(){Valor=0},new(){Valor=0}]});
        Assert.Null(controller.TempData["EquipeErro"]);
        var fechada=await banco.Detalhe(id);
        Assert.Equal(SituacaoAtendimento.AguardandoLimpeza,fechada.Situacao);Assert.Equal(0m,fechada.Total);
        Assert.Empty(fechada.Pagamentos);Assert.Equal(comCortesia?20m:0m,fechada.Subtotal);
        Assert.Equal(comCortesia?1:0,fechada.Itens.Count);
    }

    [Fact]
    public async Task FalhaNaGravacaoNaoFechaContaNemDeixaRecebimentoOuHistoricoParcial()
    {
        using var banco=new BancoSalao();var id=await banco.Abrir();
        await banco.Adicionar(id,1);await banco.PrepararItem(id);await banco.Entregar(id);
        var comanda=await banco.Detalhe(id);var movimentosAntes=await banco.Db.MovimentosSalao.CountAsync();
        await banco.Db.Database.ExecuteSqlRawAsync("CREATE TRIGGER falhar_recebimento BEFORE INSERT ON PagamentosPresenciais BEGIN SELECT RAISE(ABORT,'simulada'); END;");
        var controller=Controller(banco);
        await controller.Fechar(new(){AtendimentoId=id,Versao=comanda.Versao,ChaveSolicitacao=Guid.NewGuid(),
            PagamentoExternoConferido=true,Pagamentos=[new(){Valor=20m}]});
        Assert.Contains("não puderam ser salvos",Assert.IsType<string>(controller.TempData["EquipeErro"]));
        var depois=await banco.Detalhe(id);
        Assert.Equal(SituacaoAtendimento.Aberto,depois.Situacao);Assert.Null(depois.FechadoEmUtc);
        Assert.Equal(comanda.Versao,depois.Versao);Assert.Empty(depois.Pagamentos);
        Assert.Equal(movimentosAntes,await banco.Db.MovimentosSalao.CountAsync());
    }

    private sealed class TempDataEmMemoria:ITempDataProvider
    {
        public IDictionary<string,object> LoadTempData(HttpContext context)=>new Dictionary<string,object>();
        public void SaveTempData(HttpContext context,IDictionary<string,object> values){}
    }
}
