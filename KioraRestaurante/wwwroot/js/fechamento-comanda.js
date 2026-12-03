// O servidor continua responsável pelos valores, permissões e pela confirmação do fechamento.
(() => {
    "use strict";
    const centavos = texto => {
        const valor = String(texto ?? "").trim().replace(",", ".");
        if (!/^\d{1,8}(\.\d{1,2})?$/.test(valor)) return null;
        const [reais, fracao = ""] = valor.split(".");
        return Number(reais) * 100 + Number(fracao.padEnd(2, "0"));
    };
    const conferir = (total, recebimentos) => {
        const valorTotal = centavos(total);
        const valores = recebimentos.map(centavos);
        if (valorTotal === null || valores.some(v => v === null)) return { tipo: "invalido" };
        const soma = valores.reduce((acumulado, valor) => acumulado + valor, 0);
        const falta = valorTotal - soma;
        return { tipo: falta === 0 ? "conferido" : falta > 0 ? "faltante" : "excedente", soma, falta };
    };
    if (typeof module !== "undefined" && module.exports) module.exports = { centavos, conferir };
    if (typeof document === "undefined") return;
    const dinheiro = valor => (valor / 100).toLocaleString("pt-BR", { style: "currency", currency: "BRL" });

    document.querySelectorAll("[data-fechamento-comanda]").forEach(form => {
        const lista = form.querySelector("[data-recebimentos]");
        const modelo = form.querySelector("[data-modelo-recebimento]");
        const adicionar = form.querySelector("[data-adicionar-recebimento]");
        const saida = form.querySelector("[data-conferencia-recebimento]");
        const confirmar = form.querySelector("[data-confirmar-fechamento]");
        if (!saida || !confirmar) return;
        const bloqueado = confirmar.disabled;
        const textoConfirmar = confirmar.textContent;
        const linhas = () => [...(lista?.querySelectorAll("[data-recebimento]") ?? [])];
        const atualizar = () => {
            const valores = [...form.querySelectorAll("[data-valor-recebido]")];
            const resultado = conferir(form.dataset.total, valores.map(campo => campo.value));
            saida.dataset.estado = resultado.tipo;
            saida.textContent = resultado.tipo === "invalido" ? "Confira os valores recebidos. Use até duas casas decimais, como 25,90."
                : resultado.tipo === "conferido" ? (centavos(form.dataset.total) === 0 ? "Conta sem cobrança. Confira a cortesia ou a ausência de consumo antes de encerrar." : `Soma conferida: ${dinheiro(resultado.soma)}.`)
                : resultado.tipo === "faltante" ? `Registrado ${dinheiro(resultado.soma)}. Faltam ${dinheiro(resultado.falta)}.`
                : `Os recebimentos ultrapassam a conta em ${dinheiro(-resultado.falta)}.`;
            return resultado;
        };
        const numerar = () => {
            const recebimentos = linhas();
            recebimentos.forEach((linha, indice) => {
                linha.querySelector("[data-titulo-recebimento]").textContent = `Recebimento ${indice + 1}`;
                linha.querySelectorAll("[data-campo-recebimento]").forEach(campo => {
                    campo.name = `Pagamentos[${indice}].${campo.dataset.campoRecebimento}`;
                    campo.id = `fechamento-${campo.dataset.campoRecebimento}-${indice}`;
                });
                linha.querySelectorAll("[data-label-recebimento]").forEach(label => {
                    label.htmlFor = `fechamento-${label.dataset.labelRecebimento}-${indice}`;
                });
                const remover = linha.querySelector("[data-remover-recebimento]");
                remover.hidden = recebimentos.length === 1;
                remover.setAttribute("aria-label", `Remover recebimento ${indice + 1}`);
            });
            if (adicionar) adicionar.disabled = recebimentos.length >= 20;
            atualizar();
        };
        if (lista && modelo && adicionar) {
            adicionar.hidden = false;
            adicionar.addEventListener("click", () => {
                if (linhas().length >= 20) return;
                const linha = modelo.content.firstElementChild.cloneNode(true);
                linha.querySelector("[data-valor-recebido]").value = "";
                lista.append(linha);
                numerar();
                linha.querySelector("[data-valor-recebido]").focus();
            });
            lista.addEventListener("click", evento => {
                const remover = evento.target.closest("[data-remover-recebimento]");
                if (!remover || linhas().length <= 1) return;
                const indice = linhas().indexOf(remover.closest("[data-recebimento]"));
                remover.closest("[data-recebimento]").remove();
                numerar();
                const destino = linhas()[Math.max(0, indice - 1)];
                destino.querySelector("[data-valor-recebido]").focus();
            });
        }
        form.addEventListener("input", evento => {
            if (evento.target.matches("[data-valor-recebido]")) evento.target.setCustomValidity("");
            atualizar();
        });
        form.addEventListener("invalid", evento => {
            if (!evento.target.matches("[data-valor-recebido]")) return;
            evento.target.setCustomValidity(evento.target.validity.valueMissing ? "Informe o valor recebido ou remova este recebimento." : "Informe um valor como 25,90, sem separador de milhar.");
        }, true);
        form.addEventListener("submit", evento => {
            if (form.dataset.enviando === "true" || atualizar().tipo !== "conferido") {
                evento.preventDefault();
                saida.focus();
                return;
            }
            if (!form.reportValidity()) { evento.preventDefault(); return; }
            form.dataset.enviando = "true";
            confirmar.disabled = true;
            confirmar.textContent = "Registrando fechamento…";
        });
        // Voltar pelo navegador permite conferir a tela novamente; o servidor trata reenvios pela mesma chave.
        window.addEventListener("pageshow", () => {
            delete form.dataset.enviando;
            confirmar.disabled = bloqueado;
            confirmar.textContent = textoConfirmar;
        });
        numerar();
    });
})();
