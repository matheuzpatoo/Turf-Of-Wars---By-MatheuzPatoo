# TurfWars - Complemento de Batalhas

**Versão atual (`main`): 0.0.38 — Complemento de Batalhas.** Salva as marcações do Cheats em um arquivo próprio.

Adições de MatheuzPatoo para o **TurfWars 1.4.4 IL2CPP** da Wood Studios, para Schedule I.

## Instalação

1. Instale o TurfWars original e suas dependências.
2. Baixe [TurfWars-Complemento.dll](./Mods/TurfWars-Complemento.dll?raw=true) e coloque na pasta `Mods` ao lado da DLL original.
3. Se estiver migrando de uma versão de testes, retire `MatheuzPatoo.TurfWars.Batalhas.dll` da pasta `Mods`. Se usava a DLL base pré-traduzida, restaure a original da Wood Studios.

A [tradução PT-BR](https://github.com/matheuzpatoo/TurfWars-PT-BR) é opcional e tem repositório próprio.

## Funcionalidades

- Guerras entre gangues às **10h, 15h e 21h** do jogo, com fila para horários que coincidirem com outra disputa.
- Confrontos em campo quando há jogadores próximos, com recrutas e armas variados, perseguição de rivais e rotas externas.
- Participação policial, disputa pela posse do território, retirada dos sobreviventes e recolhimento de corpos por distância.
- Indicador no mapa durante a disputa e a retirada.
- App **Cheats** com atalhos para **09:55**, **14:55** e **20:55**, teste de batalha próxima e encerramento manual.
- Logs persistentes em `UserData\TurfWars\Logs`, incluindo posições, mudanças de estado e ocupação dos territórios.

## Marcar pontos de batalha

No Cheats, use **Atacantes (coord.)**, **Defensores (coord.)** ou **Ponto de encontro (coord.)** no local desejado. Cada botão copia XYZ, o território mais próximo e a distância ao ponto do território. Os registros novos ficam em `UserData\TurfWars\Marcacoes.txt` e são preservados entre sessões.
