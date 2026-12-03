using System.Text.RegularExpressions;
using KioraRestaurante.DTOs.Salao;
using KioraRestaurante.Models.Salao;
using KioraRestaurante.ViewModels.Salao;
using Xunit;

namespace KioraRestaurante.Tests;

public class FechamentoComandaRazorTests
{
    private static ComandaDetalhesDTO Comanda(decimal total=54m) => new(
        Guid.NewGuid(),1,"Mesa de teste","Grupo fictício",2,1,"Garçom de teste",SituacaoAtendimento.Aberto,
        DateTime.UtcNow,null,Guid.NewGuid(),total,0,total,null,[],[],[]);

    [Fact]
    public async Task FechamentoFicaForaDaColunaLateralERecebeAtalhoNoResumo()
    {
        await using var telas=new GerenciamentoRazorTests.Telas();
        var html=await telas.Render("~/Views/Restaurante/Comanda.cshtml",new ComandaSalaoViewModel(Comanda(),[],[]),"Administrador",controller:"Restaurante");
        var aside=html.IndexOf("<aside class=\"comanda-resumo\"",StringComparison.Ordinal);
        var fimAside=html.IndexOf("</aside>",aside,StringComparison.Ordinal);
        var formulario=html.IndexOf("id=\"fechamentoMesa\"",StringComparison.Ordinal);
        Assert.True(aside>=0&&fimAside>aside&&formulario>fimAside);
        Assert.Contains("href=\"#fechamentoMesa\"",html);
        Assert.Contains("data-confirmar-fechamento",html);
    }

    [Fact]
    public async Task CamposExtrasSaoInertesAteAdicionarUmaFormaDePagamento()
    {
        await using var telas=new GerenciamentoRazorTests.Telas();
        var html=await telas.Render("~/Views/Restaurante/_FechamentoComanda.cshtml",Comanda(),"Administrador",controller:"Restaurante");
        var ativo=Regex.Replace(html,@"<template\b[\s\S]*?</template>|<noscript\b[\s\S]*?</noscript>","");
        Assert.Single(Regex.Matches(ativo,"data-valor-recebido").Cast<Match>());
        Assert.Contains("value=\"54,00\"",ativo);
        Assert.Contains("data-modelo-recebimento",html);Assert.Contains("data-adicionar-recebimento",ativo);
        Assert.DoesNotContain("<details",html);
        Assert.Contains("name=\"PagamentoExternoConferido\"",html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContaZeroExplicaAusenciaDeCobrancaSemSolicitarPagamentoFalso(bool cortesia)
    {
        await using var telas=new GerenciamentoRazorTests.Telas();
        var comanda=Comanda(0) with {Subtotal=cortesia?54:0,Desconto=cortesia?54:0};
        var html=System.Net.WebUtility.HtmlDecode(await telas.Render("~/Views/Restaurante/_FechamentoComanda.cshtml",comanda,"Administrador",controller:"Restaurante"));
        Assert.DoesNotContain("data-valor-recebido",html);
        Assert.Contains(cortesia?"Cortesia integral":"sem consumo",html);
        Assert.Contains("Nenhum pagamento será registrado",html);
        Assert.Contains("data-confirmar-fechamento",html);
    }

    [Theory]
    [InlineData(SituacaoPreparo.NaFila)]
    [InlineData(SituacaoPreparo.EmPreparo)]
    [InlineData(SituacaoPreparo.Pronto)]
    public async Task ItensAindaNaoEntreguesMantemAvisoEBotaoBloqueado(SituacaoPreparo situacao)
    {
        await using var telas=new GerenciamentoRazorTests.Telas();
        var comanda=Comanda() with {Itens=[new(Guid.NewGuid(),1,"Ramen",1,54,null,null,null,situacao,DateTime.UtcNow,Guid.NewGuid(),null)]};
        var html=System.Net.WebUtility.HtmlDecode(await telas.Render("~/Views/Restaurante/_FechamentoComanda.cshtml",comanda,"Administrador",controller:"Restaurante"));
        Assert.Contains("Entregue ou corrija",html);
        Assert.Matches(@"<button[^>]*data-confirmar-fechamento[^>]*disabled",html);
    }
}
