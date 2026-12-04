using KioraRestaurante.Filters;
using KioraRestaurante.Models.Enums;
using KioraRestaurante.DTOs.Usuario;
using KioraRestaurante.ViewModels;
using System.ComponentModel.DataAnnotations;

/* Permite utilizar Controller, IActionResult, HttpGet, HttpPost
   e outros recursos do ASP.NET Core MVC. */
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

// Recursos de autenticação do ASP.NET Core.
using Microsoft.AspNetCore.Authentication;

// Esquema de autenticação por Cookie.
using Microsoft.AspNetCore.Authentication.Cookies;

/* Permite criar as informações que serão armazenadas
   dentro do Cookie de autenticação. */
using System.Security.Claims;
using KioraRestaurante.Services.Autenticacao;
using KioraRestaurante.Services.Email;
using KioraRestaurante.Services.Usuarios;
using KioraRestaurante.ViewModels.Conta;

namespace KioraRestaurante.Controllers
{
    // Controller responsável pelas operações relacionadas à conta do usuário.
    [AutoValidateAntiforgeryToken]
    public class ContaController : Controller
    {
        //Guarda uma referência para a interface IUsuarioServices.
        // Guarda uma referência para o serviço de usuários.
        private readonly IUsuarioService _usuarioService;

        // Guarda uma referência para o serviço responsável pelo envio de e-mails.
        private readonly IEmailService _emailService;

        public ContaController(
            IUsuarioService usuarioService,
            IEmailService emailService)
        {
            //instância de IUsuarioServices.
            // Guarda o Service recebido na variável privada.
            _usuarioService = usuarioService;

            // Guarda o serviço de e-mail recebido pela injeção de dependência.
            _emailService = emailService;
        }

        /* ---- MÉTODOS AUXILIARES ---- */

        // Obtém o Id do usuário armazenado no cookie de autenticação.
        private int? ObterUsuarioId()
        {
            var id = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!int.TryParse(id, out int usuarioId))
                return null;

            return usuarioId;
        }

        /* Cria as informações do usuário que serão armazenadas
           no cookie de autenticação. */
        private static ClaimsPrincipal CriarPrincipal(
            UsuarioResponseDTO usuario, Guid? versaoSessao = null)
        {
            // Cria as informações que serão armazenadas no Cookie de autenticação.
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
                new Claim(ClaimTypes.Name, usuario.Nome),
                new Claim(ClaimTypes.Email, usuario.Email),
                new Claim(ClaimTypes.Role, usuario.Tipo.ToString()),
                new Claim(ValidarSessaoUsuario.ClaimVersaoSessao, (versaoSessao ?? usuario.VersaoSessao).ToString())
            };

            //Cria a identidade utilizando o esquema e autenticação por Cookie.
            // Cria a identidade utilizando o esquema de autenticação por Cookie.
            var identidade = new ClaimsIdentity(
                claims,
                CookieAuthenticationDefaults.AuthenticationScheme);

            // Cria o objeto que representa o usuário autenticado.
            return new ClaimsPrincipal(identidade);
        }

        // Retorna a primeira mensagem gerada pelas validações do formulário.
        private string ObterPrimeiroErroValidacao()
        {
            // Obtém a primeira mensagem de validação encontrada.
            // Dessa forma, o sistema poderá apresentar mensagens ao usuário.
            return ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .FirstOrDefault()
                ?? "Verifique os dados informados.";
        }

        /* ---- CADASTRO ---- */

        [HttpGet]
        public IActionResult Cadastro()
        {
            return RedirectToAction("Index", "Home");
        }

        [HttpPost]
        public IActionResult Cadastro(CadastroUsuarioViewModel model)
        {
            // Verifica se os dados enviados pelo formulário
            // passaram pelas validações do ViewModel.
            if (!ModelState.IsValid)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = ObterPrimeiroErroValidacao()
                });
            }

            // Verifica se já existe um usuário cadastrado
            // utilizando o e-mail informado.
            if (_usuarioService.EmailExiste(model.Email))
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Este e-mail já está cadastrado."
                });
            }

            // Cria uma nova entidade Usuario utilizando
            // os dados recebidos do formulário.
            var dto = new UsuarioCadastroDTO
            {
                Nome = model.Nome,
                Email = model.Email,
                Senha = model.Senha,
                ConfirmarSenha = model.ConfirmarSenha,
                AceiteTermos = model.AceiteTermos
            };

            _usuarioService.Cadastrar(dto);

            return Ok(new
            {
                sucesso = true,
                mensagem = "Conta criada com sucesso!"
            });
        }

        [HttpPost("/api/equipe/login")]
        [ServiceFilter(typeof(LimitarTentativasLogin))]
        public Task<IActionResult> LoginAplicativo([FromForm] LoginViewModel model) => Login(model);

        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            return RedirectToAction(
                "Index",
                "Home",
                new
                {
                    abrirLogin = true,
                    returnUrl = ObterDestinoLocal(returnUrl)
                });
        }

        // Somente caminhos locais podem ser retomados após a autenticação.
        private string? ObterDestinoLocal(string? returnUrl)
        {
            return Url.IsLocalUrl(returnUrl) ? Url.Content(returnUrl) : null;
        }

        [HttpPost]
        [ServiceFilter(typeof(LimitarTentativasLogin))]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = ObterPrimeiroErroValidacao()
                });
            }

            var dto = new UsuarioLoginDTO
            {
                Email = model.Email,
                Senha = model.Senha
            };

            // Procura o usuário pelo e-mail e verifica a senha.
            var usuario = _usuarioService.Autenticar(dto);

            if (usuario == null)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "E-mail ou senha incorretos."
                });
            }

            // Cria o objeto que representa o usuário autenticado.
            var principal = CriarPrincipal(usuario);

            /* Cria o Cookie de autenticação no navegador.
               A partir deste momento o ASP.NET Core poderá
               reconhecer o usuário nas próximas requisições. */
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal);

            return Ok(new
            {
                sucesso = true,
                mensagem = $"Bem-vindo(a), {usuario.Nome}!",
                nome = usuario.Nome,
                redirecionarPara = ObterDestinoLocal(model.ReturnUrl) ??
                    (usuario.Tipo is not (TipoUsuario.Cliente or TipoUsuario.Administrador)
                        ? Url.Action("Index", "Restaurante")
                        : null)
            });
        }

        /* ---- RECUPERAÇÃO DE SENHA ---- */

        [HttpPost]
        [ServiceFilter(typeof(LimitarRecuperacaoSenha))]
        public async Task<IActionResult> EsqueciSenha(
            [FromForm] EsqueciSenhaViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Informe um e-mail válido."
                });
            }

            var dto = new UsuarioSolicitarRecuperacaoDTO
            {
                Email = model.Email
            };

            // Gera o código de recuperação e salva no banco.
            var codigo = _usuarioService.GerarTokenRecuperacao(dto);

            /*
             * Não informamos se o e-mail existe ou não,
             * evitando a enumeração de contas cadastradas.
             *
             * Porém, somente enviamos o código caso o usuário
             * realmente exista e esteja ativo.
             */
            /*Não informamos se o e-mail existe ou não,
            evitando a enumeração de contas cadastradas.*/
            if (codigo != null)
            {
                // Usa o endereço cadastrado, evitando enviar para uma variação aceita pela collation do banco.
                var enviado = await _emailService.EnviarCodigoRecuperacaoSenhaAsync(codigo.Email, codigo.Codigo);
                if (!enviado) _usuarioService.InvalidarCodigoRecuperacao(codigo);
            }

            return Ok(new
            {
                sucesso = true,
                mensagem =
                    "Se o e-mail estiver cadastrado, você receberá um código para recuperar sua senha."
            });
        }

        // Valida o código enviado por e-mail para recuperação de senha.
        [HttpPost]
        [ServiceFilter(typeof(LimitarRecuperacaoSenha))]
        public IActionResult ValidarCodigoRecuperacao(
            [FromForm] ValidarCodigoRecuperacaoViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Informe um código de 6 dígitos."
                });
            }

            var codigoValido = _usuarioService
                .ValidarCodigoRecuperacao(model.Email, model.Codigo);

            if (!codigoValido)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Código inválido ou expirado."
                });
            }

            return Ok(new
            {
                sucesso = true,
                mensagem = "Código validado com sucesso."
            });
        }

        // Redefine a senha utilizando o código de recuperação validado.
        [HttpPost]
        [ServiceFilter(typeof(LimitarRecuperacaoSenha))]
        public IActionResult RedefinirSenha(
            [FromForm] RedefinirSenhaViewModel model)
        {
            // Verifica se os dados enviados pela etapa de redefinição
            // passaram pelas validações da ViewModel.
            if (!ModelState.IsValid)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = ObterPrimeiroErroValidacao()
                });
            }

            // Converte os dados recebidos da ViewModel
            // para o DTO utilizado pelo UsuarioService.
            var dto = new UsuarioRedefinirSenhaDTO
            {
                Email = model.Email,
                Token = model.Codigo,
                NovaSenha = model.NovaSenha,
                ConfirmarNovaSenha = model.ConfirmarNovaSenha
            };

            // Solicita ao Service a alteração da senha.
            var senhaRedefinida = _usuarioService.RedefinirSenha(dto);

            // Caso o código seja inválido ou esteja expirado.
            if (!senhaRedefinida)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Código inválido ou expirado."
                });
            }

            // Informa ao JavaScript que a senha foi alterada.
            return Ok(new
            {
                sucesso = true,
                mensagem = "Senha redefinida com sucesso!"
            });
        }

        /* ---- LOGOUT ---- */

        // Permite acesso somente para usuários autenticados.
        [Authorize]
        [HttpPost]
        public async Task<IActionResult> Logout()
        {
            // Remove o Cookie que mantém o usuário autenticado.
            await HttpContext.SignOutAsync(
                CookieAuthenticationDefaults.AuthenticationScheme);

            // Depois de sair, retorna para a página inicial.
            return RedirectToAction("Index", "Home");
        }

        /* ---- MEU PERFIL ---- */

        // Permite acesso somente para usuários autenticados.
        [Authorize]
        [HttpGet]
        public IActionResult MeuPerfil()
        {
            var usuarioId = ObterUsuarioId();

            // Verifica se o id foi encontrado no Cookie de autenticação.
            if (usuarioId == null)
                return RedirectToAction("Index", "Home");

            // Procura o usuário no banco de dados utilizando o id.
            var usuario = _usuarioService.BuscarPorId(usuarioId.Value);

            if (usuario == null)
                return RedirectToAction("Index", "Home");

            // Envia o usuário encontrado para a View MeuPerfil.cshtml.
            return View(usuario);
        }

        /* ---- EDITAR PERFIL ---- */

        // Esta ação será responsável por carregar os dados atuais
        // do usuário para a edição do perfil.
        [Authorize]
        [HttpGet]
        public IActionResult EditarPerfil()
        {
            return RedirectToAction(nameof(MeuPerfil));
        }

        /* ---- EDITAR PERFIL ---- */

        [Authorize]
        [HttpPost]
        public async Task<IActionResult> EditarPerfil(
            EditarPerfilViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = ObterPrimeiroErroValidacao()
                });
            }

            var usuarioId = ObterUsuarioId();
            var versaoValida = Guid.TryParse(User.FindFirstValue(ValidarSessaoUsuario.ClaimVersaoSessao), out var versaoSessao)
                && versaoSessao != Guid.Empty;

            if (usuarioId == null || !versaoValida)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Não foi possível identificar o usuário."
                });
            }

            if (_usuarioService.EmailExisteParaOutroUsuario(
                    model.Email,
                    usuarioId.Value))
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem =
                        "Este e-mail já está sendo utilizado por outra conta."
                });
            }

            var dto = new UsuarioAtualizarPerfilDTO
            {
                Nome = model.Nome,
                Email = model.Email
            };

            var atualizado = _usuarioService.AtualizarPerfil(
                usuarioId.Value,
                dto);

            if (!atualizado)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Usuário não encontrado."
                });
            }

            // Busca os dados atualizados para renovar o cookie.
            var usuario = _usuarioService.BuscarPorId(usuarioId.Value);

            if (usuario == null)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Usuário não encontrado."
                });
            }

            // Mantém a versão recebida: editar o perfil não pode restaurar uma sessão revogada durante a requisição.
            var principal = CriarPrincipal(usuario, versaoSessao);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal);

            return Ok(new
            {
                sucesso = true,
                mensagem = "Perfil atualizado com sucesso!",
                nome = usuario.Nome
            });
        }

        /* ---- ALTERAR SENHA ---- */

        [Authorize]
        [HttpPost]
        public async Task<IActionResult> AlterarSenha(AlterarSenhaViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = ObterPrimeiroErroValidacao()
                });
            }

            var usuarioId = ObterUsuarioId();
            var versaoValida = Guid.TryParse(User.FindFirstValue(ValidarSessaoUsuario.ClaimVersaoSessao), out var versaoSessao)
                && versaoSessao != Guid.Empty;

            if (usuarioId == null || !versaoValida)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Não foi possível identificar o usuário."
                });
            }

            var dto = new UsuarioAlterarSenhaDTO
            {
                SenhaAtual = model.SenhaAtual,
                NovaSenha = model.NovaSenha,
                ConfirmarNovaSenha = model.ConfirmarNovaSenha
            };

            var novaVersao = _usuarioService.AlterarSenha(usuarioId.Value, dto, versaoSessao);

            if (novaVersao == null)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "A senha atual está incorreta ou sua sessão expirou. Entre novamente se necessário."
                });
            }

            // Somente esta sessão recebe a versão criada pela alteração; as demais são recusadas no próximo acesso.
            var claims = User.Claims.Where(c => c.Type != ValidarSessaoUsuario.ClaimVersaoSessao).ToList();
            claims.Add(new Claim(ValidarSessaoUsuario.ClaimVersaoSessao, novaVersao.Value.ToString()));
            var identidade = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identidade));

            return Ok(new
            {
                sucesso = true,
                mensagem = "Senha alterada com sucesso! As outras sessões foram encerradas."
            });
        }

        /* ---- DESATIVAR CONTA ---- */

        // Permite acesso somente para usuários autenticados.
        [Authorize]
        [HttpPost]
        public async Task<IActionResult> DesativarConta()
        {
            // Obtém o Id do usuário através do Cookie de autenticação.
            var usuarioId = ObterUsuarioId();

            // Verifica se foi possível identificar o usuário logado.
            if (usuarioId == null)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = "Não foi possível identificar o usuário."
                });
            }

            // Solicita ao Service a desativação da conta.
            bool desativado;

            try
            {
                if (!Guid.TryParse(User.FindFirstValue(ValidarSessaoUsuario.ClaimVersaoSessao), out var versaoSessao))
                    return Unauthorized(new { sucesso = false, mensagem = "Sua sessão expirou. Entre novamente." });
                desativado = _usuarioService.DesativarConta(
                    usuarioId.Value, versaoSessao);
            }
            catch (ValidationException ex)
            {
                return BadRequest(new
                {
                    sucesso = false,
                    mensagem = ex.Message
                });
            }

            if (!desativado)
                return Unauthorized(new { sucesso = false, mensagem = "Sua sessão expirou. Entre novamente." });

            // Remove o Cookie de autenticação e encerra a sessão.
            await HttpContext.SignOutAsync(
                CookieAuthenticationDefaults.AuthenticationScheme);

            // Informa ao JavaScript que a conta foi desativada com sucesso.
            return Ok(new
            {
                sucesso = true,
                mensagem = "Sua conta foi desativada com sucesso.",
                redirecionarPara = Url.Action("Index", "Home") ?? "/"
            });
        }
    }
}