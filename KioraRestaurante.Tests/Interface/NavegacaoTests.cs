using System.Text.Json;
using KioraRestaurante.Controllers;
using KioraRestaurante.DTOs.Usuario;
using KioraRestaurante.Models.Enums;
using KioraRestaurante.ViewModels;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using KioraRestaurante.Services.Usuarios;
using KioraRestaurante.ViewModels.Conta;

namespace KioraRestaurante.Tests;

public class NavegacaoTests
{
    [Theory]
    [InlineData("/Pedido/Checkout?origem=menu", "/Pedido/Checkout?origem=menu")]
    [InlineData("~/Pedido/Checkout", "/Pedido/Checkout")]
    [InlineData("/Conta/MeuPerfil", "/Conta/MeuPerfil")]
    [InlineData("https://externo.example/", null)]
    [InlineData("//externo.example/", null)]
    [InlineData("/\\externo.example/", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/\n/externo.example/", null)]
    [InlineData(null, null)]
    public async Task LoginPreservaSomenteRetornosLocaisNoGetENoPost(string? solicitado, string? esperado)
    {
        using var provider = CriarServicos();
        var controller = CriarController(provider);
        var get = Assert.IsType<RedirectToActionResult>(controller.Login(solicitado));
        Assert.Equal("Home", get.ControllerName);
        Assert.Equal(esperado, get.RouteValues!["returnUrl"]);
        var post = Assert.IsType<OkObjectResult>(await controller.Login(new LoginViewModel
        {
            Email = "cliente@teste.local", Senha = "Teste123!", ReturnUrl = solicitado
        }));
        var json = JsonSerializer.SerializeToElement(post.Value);
        Assert.True(json.GetProperty("sucesso").GetBoolean());
        Assert.Equal(esperado, json.GetProperty("redirecionarPara").GetString());
    }

    [Theory]
    [InlineData(TipoUsuario.Cliente, null, null)]
    [InlineData(TipoUsuario.Administrador, null, null)]
    [InlineData(TipoUsuario.Administrador, "https://externo.example/", null)]
    [InlineData(TipoUsuario.Administrador, "//externo.example/", null)]
    [InlineData(TipoUsuario.Administrador, "/Admin/Pedidos", "/Admin/Pedidos")]
    [InlineData(TipoUsuario.Gerente, null, "/Restaurante")]
    [InlineData(TipoUsuario.Garcom, null, "/Restaurante")]
    [InlineData(TipoUsuario.Portaria, null, "/Restaurante")]
    [InlineData(TipoUsuario.Cozinha, null, "/Restaurante")]
    [InlineData(TipoUsuario.Gerente, "/Restaurante/Mesas", "/Restaurante/Mesas")]
    [InlineData(TipoUsuario.Garcom, "https://externo.example/", "/Restaurante")]
    public async Task LoginMantemAdministradorNaHomeERetomaDestinoSolicitado(TipoUsuario tipo, string? retorno, string? esperado)
    {
        using var provider = CriarServicos();
        var controller = CriarController(provider, tipo);
        var resultado = Assert.IsType<OkObjectResult>(await controller.Login(new LoginViewModel
        {
            Email = "conta@teste.local", Senha = "Teste123!", ReturnUrl = retorno
        }));
        var json = JsonSerializer.SerializeToElement(resultado.Value);
        Assert.True(json.GetProperty("sucesso").GetBoolean());
        Assert.Equal(esperado, json.GetProperty("redirecionarPara").GetString());
    }

    private static ServiceProvider CriarServicos()
    {
        var servicos = new ServiceCollection();
        servicos.AddLogging();
        servicos.AddDataProtection().UseEphemeralDataProtectionProvider();
        servicos.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        return servicos.BuildServiceProvider();
    }

    private static ContaController CriarController(IServiceProvider provider, TipoUsuario tipo = TipoUsuario.Cliente)
    {
        var http = new DefaultHttpContext { RequestServices = provider };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost");
        var controller = new ContaController(new UsuarioLoginFalso(tipo), new EmailServiceFalso())
        {
            ControllerContext = new ControllerContext { HttpContext = http, RouteData = new RouteData() }
        };
        controller.Url = new UrlNavegacao(controller.ControllerContext);
        return controller;
    }

    // Mantém a validação real de retornos locais e fornece as rotas usadas no login.
    private sealed class UrlNavegacao(ActionContext contexto) : UrlHelper(contexto)
    {
        public override string? Action(UrlActionContext contexto) => contexto.Controller switch
        {
            "Restaurante" => "/Restaurante",
            "Home" => "/",
            _ => throw new InvalidOperationException("Destino de login inesperado.")
        };
    }

    private sealed class UsuarioLoginFalso(TipoUsuario tipo = TipoUsuario.Cliente) : IUsuarioService
    {
        public UsuarioResponseDTO? Autenticar(UsuarioLoginDTO dto) => new()
        {
            Id = 1, Nome = "Cliente", Email = dto.Email, Tipo = tipo,
            Ativo = true, VersaoSessao = Guid.NewGuid()
        };
        public bool EmailExiste(string email) => throw new NotSupportedException();
        public UsuarioResponseDTO Cadastrar(UsuarioCadastroDTO dto) => throw new NotSupportedException();
        public RecuperacaoSenhaGeradaDTO? GerarTokenRecuperacao(UsuarioSolicitarRecuperacaoDTO dto) => throw new NotSupportedException();
        public bool ValidarCodigoRecuperacao(string email, string codigo) => throw new NotSupportedException();
        public void InvalidarCodigoRecuperacao(RecuperacaoSenhaGeradaDTO recuperacao) => throw new NotSupportedException();
        public bool RedefinirSenha(UsuarioRedefinirSenhaDTO dto) => throw new NotSupportedException();
        public UsuarioResponseDTO? BuscarPorId(int usuarioId) => throw new NotSupportedException();
        public bool EmailExisteParaOutroUsuario(string email, int usuarioId) => throw new NotSupportedException();
        public bool AtualizarPerfil(int usuarioId, UsuarioAtualizarPerfilDTO dto) => throw new NotSupportedException();
        public Guid? AlterarSenha(int usuarioId, UsuarioAlterarSenhaDTO dto, Guid versaoSessao) => throw new NotSupportedException();
        public bool RevogarSessoes(int usuarioId, Guid versaoSessao) => throw new NotSupportedException();
        public bool DesativarConta(int usuarioId) => throw new NotSupportedException();
        public bool DesativarConta(int usuarioId, Guid versaoSessao) => throw new NotSupportedException();
    }
}
