using KioraRestaurante.DTOs.Salao;
using KioraRestaurante.Models.Salao;
using KioraRestaurante.ViewModels.Salao;
using Xunit;
namespace KioraRestaurante.Tests;

public class ComandaColaborativaRazorTests
{
    private static ComandaSalaoViewModel Modelo(SituacaoAtendimento situacao=SituacaoAtendimento.Aberto) => new(new(
        Guid.NewGuid(),1,"Mesa colaborativa","Grupo de teste",2,1,"Responsável",situacao,
        DateTime.UtcNow,null,Guid.NewGuid(),10m,0m,10m,null,
        [new(Guid.NewGuid(),1,"Ramen",1,10,null,null,null,SituacaoPreparo.NaFila,DateTime.UtcNow,Guid.NewGuid(),null),
         new(Guid.NewGuid(),1,"Sobremesa",1,10,null,null,null,SituacaoPreparo.Pronto,DateTime.UtcNow,Guid.NewGuid(),null)],[],[]),[],[]);

    [Theory]
    [InlineData("Garcom",1,true)]
    [InlineData("Garcom",2,false)]
    [InlineData("Gerente",2,true)]
    public async Task ColaboradorPodeLancarEEntregarMasEncerramentoECorrecaoFicamComResponsavel(string cargo,int id,bool podeEncerrar)
    {
        await using var telas=new GerenciamentoRazorTests.Telas();
        var html=await telas.Render("~/Views/Restaurante/Comanda.cshtml",Modelo(),cargo,controller:"Restaurante",usuarioId:id);
        Assert.Contains("data-comanda-aba=\"cardapio\"",html);
        Assert.Contains("Confirmar entrega",html);
        Assert.Equal(podeEncerrar,html.Contains("data-confirmar-fechamento"));
        Assert.Equal(podeEncerrar,html.Contains("comanda-correcao"));
    }
    [Theory]
    [InlineData(1,true)]
    [InlineData(2,false)]
    public async Task MesaEmLimpezaSoOfereceLiberacaoAoResponsavel(int id,bool podeLiberar)
    {
        await using var telas=new GerenciamentoRazorTests.Telas();
        var html=await telas.Render("~/Views/Restaurante/Comanda.cshtml",Modelo(SituacaoAtendimento.AguardandoLimpeza),"Garcom",controller:"Restaurante",usuarioId:id);
        Assert.Equal(podeLiberar,html.Contains("Mesa limpa: liberar atendimento"));
    }
}
