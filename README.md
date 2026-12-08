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

### Batalhas visíveis entre gangues — 0.0.14

- Quando a disputa sorteada acontece a até **90 m** de um jogador, os NPCs entram em combate. De longe, o marcador pisca por **10 segundos**. Se um jogador entrar no raio durante o aviso e houver posições livres para os NPCs, a disputa vira um confronto visível. Se ninguém chegar a tempo, a tomada é simulada.
- Cada lado sorteia **2 a 6 integrantes**, com armas variadas e cargas iniciais diferentes. Os integrantes usam as roupas do jogo. O complemento procura posições livres e verifica a linha de visão antes de selecionar um alvo.
- O marcador do ponto alterna entre as duas cores durante o confronto.
- A gangue atacante só conquista o ponto se todos os defensores morrerem e pelo menos um atacante sobreviver. Se os dois lados perderem a capacidade de lutar, a posse continua com o defensor. O confronto visível deixou de ter o limite de um minuto.

Para habilitar as batalhas, copie também `Mods/MatheuzPatoo.TurfWars.Batalhas.dll` para a pasta `Mods` do jogo. O complemento usa a DLL principal 0.0.4.

Durante a disputa, os NPCs tentam se reagrupar, atacar pelos lados e mudar de posição. Se virem um jogador a curta distância, podem atacar. Após o combate, os sobreviventes tentam fugir e reagem se forem seguidos. Corpos e sobreviventes são liberados quando ficam a mais de **110 m** dos jogadores.

Policiais nas proximidades podem entrar na disputa. Se a polícia continuar de pé e nenhum integrante das gangues estiver apto a lutar, o ponto passa para o controle da **Polícia**, com cor própria no mapa e na bandeira.

O vencedor é registrado antes da retirada dos NPCs. Cada morte registrada pode deixar uma arma recolhível no chão. Ao pegar a arma, a unidade correspondente é descontada do inventário do corpo, quando presente. O objeto é removido quando todos os jogadores se afastam mais de **110 m**. Uma luta que passa 45 segundos sem mudança na vida dos combatentes termina sem conceder o ponto ao atacante.

**Chegada das gangues.** Os defensores entram primeiro em posições livres. Depois, os atacantes embarcam, seguem em carros por uma rota do jogo e desembarcam perto do ponto. O carro pode parar em um trecho livre da rua, e os atacantes seguem a pé até os defensores. Se a rota falhar, os atacantes tentam chegar a pé por pontos livres. As falhas registram bairro e etapa no log.

**Retirada.** Se vencerem, os atacantes tentam correr de volta ao carro, embarcar e sair. Se o embarque falhar, tentam correr a pé. Os carros são verdes para Benzies, vermelhos para Los Rojos e azuis para Blue Tide. Durante o desembarque, os NPCs esperam a confirmação da saída do veículo antes de entrar em combate.

**Reações dos NPCs.** Gangsters envolvidos tentam chamar membros da sua gangue em vez de ligar para a polícia. Civis próximos tentam fugir da disputa e de quem estiver com uma arma na mão.

Na 0.0.13, os passageiros usam a saída do veículo e recebem um caminho a pé para a posição dos defensores. A chegada de carro aceita desembarque mais distante, desde que haja um caminho até o ponto. O confronto começa assim que o primeiro atacante chega ao alcance e tem linha de visão. A vida dos NPCs próprios do mod é restaurada quando são recolhidos e voltam ao grupo disponível.

### App Cheats — 0.0.6

Abra **Cheats** no celular do jogo.

- **Ir para 12:00** ajusta o relógio para o horário da disputa diária. O sorteio continua com a chance normal.
- **Testar batalha próxima** tenta iniciar um confronto no território rival mais próximo, sem esperar pelo sorteio. Aproxime-se a até 90 m de um território rival e feche o celular depois que o app confirmar o início.

**Encerrar teste** interrompe a disputa sem mudar o dono do território, recolhe os NPCs, os carros e as armas no chão e restaura a vida dos policiais mortos ou nocauteados que participaram do teste. A direção da câmera não bloqueia a entrada de NPCs ou o surgimento do comboio. No co-op, os controles ficam disponíveis para o anfitrião.

## Instalação

1. Use Schedule I IL2CPP com MelonLoader 0.7.3, S1API 3.2.3 (fork do Bars) e o pacote original do Turf Wars 1.4.4.
2. Com o jogo fechado, guarde uma cópia da DLL original.
3. Copie [`FortifyYourBase.TurfWars.dll`](Mods/FortifyYourBase.TurfWars.dll) deste repositório para a pasta `Mods` do jogo e aceite a substituição.