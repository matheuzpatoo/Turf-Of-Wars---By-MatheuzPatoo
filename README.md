# TurfWars - By MatheuzPatoo

Tradução para português brasileiro do **Turf Wars 1.4.4**, mod da Wood Studios para Schedule I.

## Funcionalidades originais

- **Conquista de territórios.** Dispute os seis bairros com os Benzies, Los Rojos e Blue Tide. Cada quarteirão tem um ponto marcado com a bandeira da gangue que o controla.
- **Reforços e chefes.** Ao atacar um ponto, você enfrenta os membros da gangue e os reforços que eles chamam. O chefe pode aparecer quando a disputa acontece no território principal da gangue.
- **Recompensa e renda diária.** Conquistar um ponto dá acesso ao dinheiro guardado pela gangue. Cada quarteirão sob seu controle rende dinheiro às 7h, com bônus de 25% ao controlar os seis.
- **Contra-ataques.** As gangues rivais podem atacar seus quarteirões. Após o aviso, você tem uma hora dentro do jogo para chegar e defender o ponto. Se não conseguir, o rival assume o controle.
- **Disputas entre rivais.** As gangues também brigam entre si e podem tomar territórios sem a sua participação. A polícia pode entrar no confronto se a briga ocorrer perto dela.
- **Aplicativo no celular.** Consulte quem controla cada quarteirão, quanto ele rende e quais ataques estão previstos. O mapa mostra a cor da gangue de cada bairro, sua posição e o ponto ameaçado.
- **Personalização da gangue.** Escolha um nome e uma entre oito cores para identificar sua gangue no aplicativo, no mapa, nas bandeiras e nos avisos.
- **Ranking de rivais.** Acompanhe os quarteirões dominados, os pontos conquistados e a quantidade de produto vendido. No modo solo, o painel mostra seu recorde. No co-op, ele registra a contribuição de cada jogador.
- **Co-op.** Todos os jogadores precisam instalar o mod. O anfitrião controla as gangues e os confrontos, e qualquer jogador pode iniciar uma disputa.
- **Integrações opcionais.** Funciona sozinho ou em conjunto com Fortify Your Base e Nightlife.

[Documentação do Turf Wars original](https://thunderstore.io/c/schedule-i/p/WoodStudios/Turf_Wars/)

## Novas funcionalidades

### Idioma nas configurações do jogo

A interface do celular, o mapa, o ranking, os menus da gangue e os principais avisos foram traduzidos. O idioma padrão é **português brasileiro**.

Com o [Mod Settings](https://thunderstore.io/c/schedule-i/p/WoodStudios/Mod_Settings/) instalado, abra **Mods → TurfWars - By MatheuzPatoo → Idioma / Language** no celular. Escolha **PTBR** ou **English** na lista. A escolha é salva pelo Mod Settings.

O título e o ícone do app exibem **TurfWars - By MatheuzPatoo**. Na paleta em PT-BR, Verde-azulado, Prata e Dourado aparecem como **Azul**, **Cinza** e **Amarelo**.

O painel do Turf Wars é reconstruído ao detectar a mudança. Os textos da paleta também acompanham o idioma selecionado.

### Batalhas visíveis entre gangues — 0.0.9

- Quando a disputa sorteada acontece a até **90 m** de um jogador, os NPCs entram em combate. De longe, o marcador pisca por **10 segundos**. Se um jogador entrar no raio durante o aviso e houver posições livres para os NPCs, a disputa vira um confronto visível. Se ninguém chegar a tempo, a tomada é simulada.
- Cada lado sorteia **2 a 6 integrantes**, com armas variadas e cargas iniciais diferentes. Os integrantes usam as roupas do jogo. O complemento procura posições livres e verifica a linha de visão antes de selecionar um alvo.
- O marcador do ponto alterna entre as duas cores durante o confronto.
- A gangue atacante só conquista o ponto se todos os defensores morrerem e pelo menos um atacante sobreviver. Se os dois lados perderem a capacidade de lutar, a posse continua com o defensor. O confronto visível deixou de ter o limite de um minuto.

Para habilitar as batalhas, copie também `Mods/MatheuzPatoo.TurfWars.Batalhas.dll` para a pasta `Mods` do jogo. O complemento usa a DLL principal 0.0.4.

Durante a disputa, os NPCs tentam se reagrupar, atacar pelos lados e mudar de posição. Se virem um jogador a curta distância, podem atacar. Após o combate, os sobreviventes tentam fugir e reagem se forem seguidos. Corpos e sobreviventes são liberados quando ficam a mais de **110 m** dos jogadores.

Policiais nas proximidades podem entrar na disputa. Se a polícia continuar de pé e nenhum integrante das gangues estiver apto a lutar, o ponto passa para o controle da **Polícia**, com cor própria no mapa e na bandeira.

O vencedor é registrado antes da retirada dos NPCs. Cada morte registrada pode deixar um modelo visual da arma no chão, removido quando todos os jogadores se afastam mais de **110 m**. Uma luta que passa 45 segundos sem mudança na vida dos combatentes termina sem conceder o ponto ao atacante.

### App Cheats — 0.0.6

Abra **Cheats** no celular do jogo.

- **Ir para 12:00** ajusta o relógio para o horário da disputa diária. O sorteio continua com a chance normal.
- **Testar batalha próxima** tenta iniciar um confronto no território rival mais próximo, sem esperar pelo sorteio. Aproxime-se a até 90 m de um território rival e feche o celular depois que o app confirmar o início.

**Encerrar teste** libera uma disputa travada sem mudar o dono do território. No co-op, os controles ficam disponíveis para o anfitrião.

## Instalação

1. Use Schedule I IL2CPP com MelonLoader 0.7.3, S1API 3.2.3 (fork do Bars) e o pacote original do Turf Wars 1.4.4.
2. Com o jogo fechado, guarde uma cópia da DLL original.
3. Copie [`FortifyYourBase.TurfWars.dll`](Mods/FortifyYourBase.TurfWars.dll) deste repositório para a pasta `Mods` do jogo e aceite a substituição.
## Versão de teste 0.0.18

Esta branch parte da versão 0.0.9. O complemento adiciona fuga rápida, reação quando o jogador insiste em seguir os NPCs, retomada de alvo e recarga no combate, perseguição policial após o fim da disputa e indicador no mapa enquanto houver sobreviventes em retirada. A vida dos NPCs do complemento volta ao normal na limpeza. A criação de armas no chão foi removida nesta versão.

### Teste 0.0.19

Defensores e atacantes procuram seus rivais dentro de 42 m do centro do confronto. O complemento mantém a arma equipada durante a busca e sincroniza a arma escolhida com o inventário do NPC. Armas caídas continuam desativadas.

### Teste 0.0.20

**Encerrar teste** recolhe os corpos e restaura a vida dos NPCs do complemento e dos policiais da disputa. A limpeza também ocorre quando todos os jogadores se afastam mais de 110 m do ponto e dos participantes. O dono do território é preservado.

### Teste 0.0.21

Os NPCs procuram a posição dos rivais por caminhos externos e são redirecionados se entrarem em áreas cobertas.

### Teste 0.0.22

O teste procura pontos externos conectados e exibe o total de atacantes e defensores. Rotas bloqueadas disparam uma corrida de desvio. O mapa continua piscando durante a retirada dos sobreviventes, e os corpos são recolhidos por distância ou pelo comando **Encerrar teste**.
