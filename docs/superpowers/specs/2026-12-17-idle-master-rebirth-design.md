# Idle Master Rebirth: design

Data: 2026-12-17

## Intenção e o porquê

O dono do projeto usava o **Idle Master Extended**
(github.com/jonas-med-ett-s/idle_master_extended). Esse programa simula jogos abertos na
Steam para receber as cartas colecionáveis dos jogos que ele já comprou. Ele quer uma versão
própria porque:

1. o login do original é por **cookies copiados do navegador** (`sessionid`,
   `steamLoginSecure`...), salvos **em texto puro** no `user.config`. Quem tem esse cookie tem
   a sessão web inteira da conta, incluindo inventário e trocas;
2. o repositório foi arquivado e o projeto, descontinuado;
3. ele não confia em software de terceiros e quer um código que ele mesmo controla;
4. o original abre **um processo `steam-idle.exe` por jogo** (até 30) e consome muito
   processamento.

Ter sucesso significa: ele abre o programa, aprova o login no celular uma vez, e o programa
farma todas as cartas sozinho e em silêncio, pela bandeja, enquanto ele usa o PC
normalmente. Nada sensível fica salvo sem criptografia, e o consumo de CPU é desprezível.

## Como o original funciona (referência)

- **Idle:** `steam-idle.exe <appid>` define `SteamAppId` e chama `SteamAPI.Init()` (Steamworks),
  apoiado no cliente Steam aberto. É um processo por jogo, cada um com uma janela WinForms.
- **O que falta farmar:** ele lê, com os cookies, `steamcommunity.com/profiles/<id>/badges`
  (todas as páginas) e `/gamecards/<appid>`, e faz o parse com HtmlAgilityPack. As páginas
  mostram "X card drops remaining" e as horas jogadas, informação que só aparece para o
  dono logado.
- **Verificação:** a cada 15 min, ou 5 min quando falta 1 carta.
- Licença **GPL-2.0**. Ver Restrições.

## Objetivos

- Login **por QR code** aprovado no app Steam Mobile. O programa nunca vê a senha.
- Token de sessão guardado **só criptografado**, num cofre do sistema operacional.
- Idle **sem processos de jogo**: uma conexão SteamKit2 informa à Steam os jogos "em execução".
- Funciona **sem o cliente Steam aberto**.
- Estratégia de farm automática e mista (ver Algoritmo).
- Pausa e retomada automáticas quando o usuário abre um jogo de verdade.
- Janela gráfica moderna (direção visual "B", ver UI) e ícone na bandeja.
- Builds para **Windows e Linux**. O usuário baixa o da sua plataforma.
- **Pronto para ser distribuído:** primeiro só para o dono, depois para amigos e talvez
  público. O repositório no GitHub começa **privado**.

## Não-objetivos (v1)

- Iniciar junto com o sistema. **O usuário quer abrir o programa manualmente.**
- Desligar o PC ao terminar (o usuário está usando o PC).
- Whitelist manual. No lugar dela, botão "rodar este agora".
- Várias contas.
- Troca, mercado ou venda de cartas, e criação de badges.
- macOS.
- Assinatura de código do executável (custa dinheiro). Fica para quando o projeto for público.
- Temas alternativos (A e C). **Ficam para depois**, mas o código já nasce preparado (ver UI).

## Anti-objetivos (o que tornaria o projeto um fracasso mesmo funcionando)

- Pedir ou guardar a senha da Steam, ou pedir para o usuário copiar cookies.
- Qualquer token ou cookie gravado em texto puro, em disco ou em log.
- Enviar dados para qualquer lugar que não seja a própria Steam: sem telemetria, sem
  servidor próprio, sem checagem de atualização em domínio de terceiros.
- Voltar a consumir CPU de forma perceptível.
- Fechar sozinho. Ele só fecha pelo "Sair" da bandeja.

## Restrições

- **Linguagem/plataforma:** C# / .NET 8 (LTS).
- **UI:** Avalonia (MVVM). Escolhida por rodar no Windows e no Linux com o mesmo código.
- **Steam:** SteamKit2 para conexão, login por QR (`SteamAuthentication` /
  `BeginAuthSessionViaQRAsync`), "jogando" (`ClientGamesPlayed`) e callbacks.
- **HTML:** HtmlAgilityPack para os badges, como no original.
- **Licença:** o original é GPL-2.0. Este projeto é **escrito do zero**, usando o original só
  como referência de comportamento (URLs, seletores, temporização). Nenhum código é copiado.
  *Decisão minha:* licença MIT. SteamKit2 (LGPL-2.1, usada como biblioteca) e Avalonia (MIT)
  são compatíveis com isso.
- A Steam permite no máximo **32** jogos "em execução" por sessão.

## Abordagens consideradas

| | Abordagem | Prós | Contras |
|---|---|---|---|
| **A (escolhida)** | Um executável Avalonia com **uma sessão SteamKit2** que faz login por QR, "jogando" e leitura de badges | Leve, sem cliente Steam aberto, um arquivo por sistema | Depende do SteamKit2 acompanhar mudanças de protocolo da Valve |
| B | SteamKit2 só para login e badges; idle via processos Steamworks como o original | Para a Steam é igual a um jogo local de verdade | Exige cliente aberto e traz de volta o consumo de CPU |
| C | Serviço em segundo plano + janela separada | O farm sobrevive à janela | Dobro de complexidade, sem ganho real: o usuário abre e fecha o programa manualmente |

Também descartado: UI em Electron/Tauri (pesado ou mistura de linguagens).
**O usuário escolheu A.**

## Comportamento (decidido com o usuário)

- O usuário abre o programa manualmente. Ele **não** inicia com o sistema.
- Fica com ícone na **bandeja** enquanto ele usa o PC.
- O **X da janela esconde** o programa na bandeja. Só o **"Sair" do menu da bandeja** encerra.
- Menu da bandeja: **Abrir · Pausar/Continuar · Sair**.
- O ícone da bandeja muda de estado: farmando / pausado / jogando outro jogo / concluído /
  precisa de login.
- Primeiro uso: a janela mostra um QR code para aprovar no Steam Mobile.
- Botão **Sair da conta**: apaga o token salvo.
- **Lista de bloqueio:** jogos que nunca são farmados (botão ⊘ na linha do jogo e uma tela
  para desbloquear).
- Botão **▶ rodar este agora** em cada jogo.
- Ao terminar tudo: notificação do sistema, o programa continua na bandeja e **verifica de
  novo a cada algumas horas** (para jogos comprados depois).
- Se o usuário abrir um jogo de verdade: pausa automática e retomada quando ele fechar.

## Arquitetura

Um processo e um projeto de aplicação, com o núcleo separado da UI para poder ser testado:

```
IdleMasterRebirth.App   (Avalonia: janelas, bandeja, ViewModels, temas)
        │
IdleMasterRebirth.Core  (sem dependência de UI)
   ├─ SteamSession      conexão SteamKit2, login QR, reconexão, callbacks
   ├─ TokenStore        grava/lê o refresh token num cofre do SO
   ├─ BadgeReader       busca e faz parse de /badges e /gamecards
   ├─ FarmPlanner       algoritmo puro: estado dos jogos → o que rodar agora
   ├─ Farmer            laço principal: aplica o plano, reage a eventos, temporiza
   └─ Settings          JSON simples (lista de bloqueio, limiar de horas, tema...)
IdleMasterRebirth.Tests
```

### Login e tokens

1. `SteamSession` conecta e inicia uma sessão de autenticação **via QR**. A UI mostra o
   QR e gera um novo quando a Steam rotaciona o código ou ele expira.
2. Aprovado no celular, a sessão recebe `RefreshToken` + `AccessToken` e faz logon com
   o refresh token.
3. `TokenStore` grava **apenas o refresh token** (e o nome da conta/SteamID):
   - **Windows:** DPAPI (`ProtectedData`, escopo `CurrentUser`) num arquivo em
     `%APPDATA%\IdleMasterRebirth\`.
   - **Linux:** Secret Service (libsecret: chaveiro do GNOME ou KWallet).
   - **Decisão minha:** se no Linux não houver Secret Service disponível, o programa
     **não grava nada** e pede o QR a cada abertura, avisando o motivo na tela. Nunca
     há fallback para arquivo em texto puro.
4. Próximas aberturas: logon direto com o refresh token. Se ele for rejeitado ou tiver
   expirado, volta para a tela do QR.
5. **Sair da conta:** revoga o token na Steam, se a API permitir (ver "Para o builder"),
   apaga do cofre e volta para a tela do QR.
6. **Logs nunca contêm tokens nem cookies.** O log fica em arquivo local com rotação.

### Leitura dos badges (o que falta farmar)

- Os cookies web são montados **em memória** a partir do access token
  (`steamLoginSecure = <steamid>||<access_token>`, mais um `sessionid` aleatório). Nunca vão
  para o disco. O access token é renovado pelo refresh token quando expira.
- Percorre todas as páginas de `/profiles/<steamid>/badges` e extrai, por jogo: appid, nome,
  cartas restantes e horas jogadas. Usa `/gamecards/<appid>` para atualizar um jogo só.
- O parser é isolado e testado com HTML salvo (fixtures).

### Algoritmo de farm (`FarmPlanner`, função pura)

Entrada: jogos com cartas restantes > 0, fora da lista de bloqueio, com as horas de cada um;
override "rodar agora"; estado de pausa. Saída: o conjunto de appids a declarar como
"jogando" (0 a 32).

Regra padrão (modo misto, inspirado na lógica observada pela comunidade e usada pelo
ArchiSteamFarm):

**O dono pediu os mesmos padrões do ArchiSteamFarm** (algoritmo "Complex", conforme a
página Performance da wiki do ASF). Segundo o ASF, a taxa de drop com mais de um jogo ao
mesmo tempo é "próxima de zero", então vários jogos juntos servem só para acumular horas.

1. **Prontos** = jogos com horas ≥ limiar (`HoursUntilCardDrops`, padrão **3h** como no ASF,
   configurável; **0** desliga o modo múltiplo e farma tudo solo).
   **Acumulando** = o resto.
2. Se existe um jogo pronto: roda **só ele** (solo), até as cartas acabarem ou até
   **10h seguidas** nele nesta sessão (`MaxFarmingTime` do ASF). Depois passa para o
   próximo, e o jogo volta para o fim da fila.
   Ordem: a mesma da página de badges (o ASF não impõe ordem por padrão).
3. Se não existe nenhum pronto: roda **até 32 jogos "acumulando" juntos** até que algum
   chegue ao limiar e vire pronto.
4. "▶ rodar este agora" passa o jogo para a frente da fila e o roda solo, mesmo que ainda
   esteja acumulando.

A Fase 0 confirma esse comportamento com a conta real. O planner é uma função isolada e
fácil de trocar.

### Detecção de drops e temporização (`Farmer`)

- **Reação imediata:** ao chegar uma notificação de item novo no inventário pela sessão
  SteamKit2, o programa relê `/gamecards/<appid>` do jogo atual e replaneja.
- **Rede de segurança:** relê o jogo atual a cada **15 min** mesmo sem notificação
  (`FarmingDelay` do ASF). No modo múltiplo, relê as horas no mesmo intervalo.
- **Tudo concluído:** notificação, estado "concluído", nova leitura completa a cada **8h**
  (`IdleFarmingPeriod` do ASF), configurável.
- **Usuário jogando de verdade:** quando a Steam informa que a conta está jogando em outra
  sessão (callback de estado de sessão de jogo / `LoggedInElsewhere`), o programa para de
  declarar jogos, mostra "pausado: você está jogando" e retoma sozinho quando a outra
  sessão para, esperando pelo menos **60 s** antes de voltar (`MinFarmingDelayAfterBlock`
  do ASF). Ele nunca derruba o jogo do usuário.
- **Decidido pelo dono:** é aceitável que o cliente Steam mostre o aviso "esta conta está
  jogando em outro computador" quando ele abre um jogo de verdade. Ele confirma, e a nossa
  sessão é derrubada e pausa. **Não** vigiamos processos locais para evitar o aviso.
- **Queda de conexão:** reconecta com espera crescente (5 s → no máximo 5 min).

## UI

**Direção visual escolhida: "B", limpo, estilo Windows 11.** Cinza-escuro neutro
(`#202020` / `#2b2b2b`), cantos arredondados, verde `#6ccb5f` para ações/farmando, azul
`#60cdff` para acumulando, etiquetas coloridas por estado. O mockup aprovado está em
`.superpowers/brainstorm/*/content/visual-style.html`.

Janela principal:

```
┌ Idle Master Rebirth ────────────────────────── fulano ▾ ┐
│ ┌ STATUS ─────┐ ┌ CARTAS ─────────────┐  [ Pausar ]     │
│ │ ● Farmando  │ │ 87 em 31 jogos      │                 │
│ └─────────────┘ └─────────────────────┘                 │
│ ┌─────────────────────────────────────────────────────┐ │
│ │ [capa] Hollow Something   (dropando)    3 ▣   ▶ ⊘    │ │
│ │ [capa] Outro Jogo ▬▬▬──   (acumulando)  4 ▣   ▶ ⊘    │ │
│ │ [capa] Space Farm 3       (na fila)     2 ▣   ▶ ⊘    │ │
│ └─────────────────────────────────────────────────────┘ │
└─────────────────────────────────────────────────────────┘
```

- Os jogos acumulando mostram barra de progresso das horas até o limiar.
- Capas vêm do CDN público da Steam (`header.jpg` do appid), com cache em disco.
- Outras telas: **Login (QR)**, **Lista de bloqueio**, **Configurações** (limiar de horas,
  intervalo de nova verificação, tema).
- **Temas:** as cores ficam em recursos de tema do Avalonia desde o início. O tema "A" (cara
  de Steam: `#1b2838`, `#66c0f4`) será só uma troca de paleta. O tema "C" (grade de capas)
  muda o layout da lista, então a lista deve ser um componente com template trocável.
  **Na v1 só existe o tema B.**
- Idioma da interface: **português** (*decisão minha*), com os textos num arquivo de
  recursos para permitir traduções depois.

## Distribuição e repositório

- Repositório git, no GitHub como **privado** (`idle-master-rebirth`), pronto para virar público.
- `dotnet publish` **self-contained, single-file** para `win-x64` e `linux-x64`.
  Executável portátil, sem instalador (*decisão minha*).
- **GitHub Actions:** build e testes em todo push/PR (Windows e Linux). Ao criar uma tag
  `v*`, gera os dois executáveis e publica uma Release com checksums SHA-256.
- README (o que é, como usar, segurança do login, aviso sobre a bandeja no GNOME e sobre os
  termos da Steam), LICENSE (MIT) e créditos ao Idle Master original como inspiração.
- Sem checagem de atualização dentro do programa. O usuário baixa as novas versões pela
  página de Releases.
- Dados do usuário: `%APPDATA%\IdleMasterRebirth\` (Windows) e
  `~/.config/idle-master-rebirth/` (Linux).

## Plano de validação (Fase 0, passa ou não passa)

Protótipo de console descartável que confirma, com a conta real do usuário:
1. login por QR funciona e o refresh token reloga depois;
2. cookies montados a partir do access token conseguem ler `/badges`;
3. `ClientGamesPlayed` com vários appids aparece como "jogando" no perfil e acumula horas;
4. drops acontecem no modo solo, e se acontecem ou não no modo múltiplo;
5. o callback de "jogando em outra sessão" dispara quando o usuário abre um jogo no PC;
6. a notificação de item novo chega quando cai uma carta.

Quem roda é o dono, porque precisa aprovar o QR no celular e deixar horas de idle. Enquanto
isso, o builder adianta o que não depende da Fase 0 (`BadgeReader`, `FarmPlanner`,
`TokenStore`).

**Se os itens 3 ou 4 falharem** (a sessão sem cliente não conta horas ou não recebe drops
nem no modo solo), o trabalho para e volta para o dono decidir. O plano B é a abordagem B
(processos Steamworks). Por isso o "jogar" fica atrás de uma interface (`IIdleDriver`), com
a implementação SteamKit2 como a padrão.

## Testes

- `FarmPlanner`: testes unitários cobrindo os casos de solo, múltiplo, override, lista de
  bloqueio, limite de 32 e pausa.
- `BadgeReader`: parse com fixtures HTML reais (anonimizadas), incluindo várias páginas e
  "sem drops restantes".
- `TokenStore`: teste de ida e volta por plataforma.
- `SteamSession` e `Farmer`: o `Farmer` depende de uma interface da sessão, então é testado
  com uma sessão falsa (eventos simulados: drop, jogando em outro lugar, queda).

## Para o builder decidir

- Estrutura exata de pastas, namespaces e injeção de dependência.
- Biblioteca para gerar o QR (ex.: QRCoder) e para o Secret Service no Linux.
- Como revogar o refresh token no logout, se o SteamKit2 expuser isso
  (`IAuthenticationService`). Se não der, apaga localmente e mostra onde revogar em
  "Dispositivos autorizados" na Steam.
- Qual callback do SteamKit2 é o mais confiável para "item novo" e para "jogando em outra
  sessão" (resultado da Fase 0).
- Suporte a ícone de bandeja no Linux: Avalonia usa StatusNotifierItem. No GNOME isso exige
  a extensão AppIndicator. Documentar no README e, sem bandeja disponível, minimizar em
  vez de esconder.
- Detalhes visuais finos (espaçamentos, ícones, animações), dentro da direção B.
