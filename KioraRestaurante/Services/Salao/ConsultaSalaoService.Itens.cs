using System.ComponentModel.DataAnnotations;
using KioraRestaurante.DTOs.Salao;
using KioraRestaurante.Models.Enums;
using KioraRestaurante.Models.Salao;
using KioraRestaurante.Services.Reservas;
using Microsoft.EntityFrameworkCore;

namespace KioraRestaurante.Services.Salao;

public partial class ConsultaSalaoService
{
    private const int ItensPorPagina = 30;

    public async Task<List<ItemOperacaoSalaoDTO>> Retiradas(int usuarioId,CancellationToken ct=default)
    {
        var usuario=await acesso.Exigir(usuarioId,ct,TipoUsuario.Garcom,TipoUsuario.Gerente);
        var itens=db.ItensComanda.AsNoTracking().Where(i=>i.Atendimento.Situacao==SituacaoAtendimento.Aberto
            &&i.Situacao==SituacaoPreparo.Pronto).OrderBy(i=>i.ProntoEmUtc).ThenBy(i=>i.EnviadoEmUtc).ThenBy(i=>i.Id);
        return await ProjetarItens(itens,AcessoSalaoService.Gestor(usuario.Tipo)).ToListAsync(ct);
    }

    public async Task<PaginaItensSalaoDTO> HistoricoItens(int usuarioId,DateOnly? dia,int? mesaId,string? uso,
        int pagina=1,CancellationToken ct=default)
    {
        uso??="entregas";
        if(uso is not ("entregas" or "cozinha"))throw new ValidationException("Escolha o histórico de entregas ou da cozinha.");
        var usuario=await acesso.Exigir(usuarioId,ct,uso=="cozinha"?TipoUsuario.Cozinha:TipoUsuario.Garcom,TipoUsuario.Gerente);
        var hoje=DateOnly.FromDateTime(HorariosReserva.Local(relogio.GetUtcNow().UtcDateTime));
        var data=dia??hoje;
        if(data.Year<2020||data>hoje)throw new ValidationException("Escolha uma data válida, de 2020 até hoje.");
        if(mesaId<=0)throw new ValidationException("Escolha uma mesa válida.");
        var inicio=HorariosReserva.Utc(data,0);
        var fim=HorariosReserva.Utc(data.AddDays(1),0);
        var itens=db.ItensComanda.AsNoTracking();

        // O dia se refere ao serviço realizado, inclusive quando a conta já foi fechada ou a mesa liberada.
        itens=uso=="entregas"
            ?itens.Where(i=>i.Situacao==SituacaoPreparo.Entregue&&i.EntregueEmUtc>=inicio&&i.EntregueEmUtc<fim)
            :itens.Where(i=>(i.Situacao==SituacaoPreparo.Pronto||i.Situacao==SituacaoPreparo.Entregue)
                &&i.ProntoEmUtc>=inicio&&i.ProntoEmUtc<fim);
        // As opções pertencem ao dia inteiro, inclusive quando a mesa está em outra página ou o filtro não tem resultados.
        var nomesMesas=await itens.Select(i=>new{Id=i.Atendimento.MesaId,Nome=i.Atendimento.NomeMesa})
            .Distinct().OrderBy(m=>m.Id).ThenBy(m=>m.Nome).ToListAsync(ct);
        var mesas=nomesMesas.GroupBy(m=>m.Id).Select(g=>new MesaHistoricoOpcaoDTO(g.Key,g.First().Nome)).ToList();
        if(mesaId.HasValue)itens=itens.Where(i=>i.Atendimento.MesaId==mesaId.Value);
        var total=await itens.CountAsync(ct);
        var paginas=Math.Max(1,(int)Math.Ceiling(total/(double)ItensPorPagina));
        pagina=Math.Clamp(pagina,1,paginas);
        var ordenados=uso=="entregas"
            ?itens.OrderByDescending(i=>i.EntregueEmUtc).ThenBy(i=>i.Id)
            :itens.OrderByDescending(i=>i.ProntoEmUtc).ThenBy(i=>i.Id);
        var resultado=await ProjetarItens(ordenados.Skip((pagina-1)*ItensPorPagina).Take(ItensPorPagina),
            usuario.Tipo==TipoUsuario.Cozinha||AcessoSalaoService.Gestor(usuario.Tipo)).ToListAsync(ct);
        return new(resultado,pagina,paginas,total,mesas);
    }

    private static IQueryable<ItemOperacaoSalaoDTO> ProjetarItens(IQueryable<ItemComanda> itens,bool podeRetomar)
        =>itens.Select(i=>new ItemOperacaoSalaoDTO(i.Id,i.AtendimentoId,i.Atendimento.MesaId,i.Atendimento.NomeMesa,
            i.NomeProduto,i.Quantidade,i.Observacao,i.Composicao,i.Situacao,DateTime.SpecifyKind(i.EnviadoEmUtc,DateTimeKind.Utc),
            i.ProntoEmUtc.HasValue?DateTime.SpecifyKind(i.ProntoEmUtc.Value,DateTimeKind.Utc):null,
            i.EntregueEmUtc.HasValue?DateTime.SpecifyKind(i.EntregueEmUtc.Value,DateTimeKind.Utc):null,i.Versao,i.Atendimento.Versao,
            podeRetomar&&i.Situacao==SituacaoPreparo.Pronto&&i.Atendimento.Situacao==SituacaoAtendimento.Aberto));
}
