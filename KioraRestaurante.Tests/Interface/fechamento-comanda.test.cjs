const test = require('node:test');
const assert = require('node:assert/strict');
const { centavos, conferir } = require('../../KioraRestaurante/wwwroot/js/fechamento-comanda.js');

test('vírgula e ponto preservam centavos, sem arredondar valores inválidos', () => {
    for (const valor of ['37,05', '37.05']) assert.equal(centavos(valor), 3705);
    assert.equal(centavos('0,01'), 1);
    assert.equal(centavos('99999999,99'), 9999999999);
    for (const valor of ['', '-1', '1.234,56', '12,345', '1e2', 'NaN']) assert.equal(centavos(valor), null);
});
test('divisão confere centavos exatamente e identifica faltas ou excesso', () => {
    assert.deepEqual(conferir('37.05', ['10,01', '20.02', '7,02']), { tipo:'conferido', soma:3705, falta:0 });
    assert.equal(conferir('54', ['30', '23,99']).tipo, 'faltante');
    assert.equal(conferir('54', ['30', '24,01']).tipo, 'excedente');
    assert.equal(conferir('0.30', ['0,10', '0,20']).tipo, 'conferido');
});
test('conta sem cobrança aceita ausência de recebimentos e recusa valor extra', () => {
    assert.equal(conferir('0', []).tipo, 'conferido');
    assert.equal(conferir('0', ['0,01']).tipo, 'excedente');
    assert.equal(conferir('54', ['54', '']).tipo, 'invalido');
    assert.equal(conferir('inválido', []).tipo, 'invalido');
});
