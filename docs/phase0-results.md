# Fase 0: resultados do probe (GO/NO-GO)

## Como rodar a Fase 0

Rode na raiz do repositorio, no WSL ou no Windows. Em todo shell novo:

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
```

Comandos:

```bash
dotnet run --project src/Dropkeeper.Probe -- login
dotnet run --project src/Dropkeeper.Probe -- badges
dotnet run --project src/Dropkeeper.Probe -- idle multi 60
dotnet run --project src/Dropkeeper.Probe -- idle solo <appid> 120
```

Notas:

- `login` mostra o QR no terminal; escaneie com o app Steam no celular. A senha nunca e pedida.
- No WSL o Secret Service (`secret-tool`) pode nao existir. Nesse caso o probe avisa
  "armazenamento de token NAO e persistente" e pede o QR a cada execucao; isso e aceitavel para o teste
  (o item 1, retomada sem QR, so pode ser verificado onde o armazenamento e persistente, como no Windows).
- `badges` grava o HTML cru em `probe-out/` (ignorado pelo git). Esses arquivos contem SteamID e nome do perfil:
  nao os commite sem anonimizar (troque SteamID, nome, avatares). O probe ja mascara `sessionid` e `webapi_token`/JWTs com `***`; confira mesmo assim antes de commitar.
- Ctrl+C limpa os jogos declarados e encerra a sessao antes de sair.
- Cada linha do console tem timestamp. Tokens e cookies nunca sao impressos.

## Checklist

### 1. Login por QR funciona e o `badges` roda numa segunda execucao sem QR (retomada do token)

- Resultado (OK / FALHOU): OK (17/12/2026, WSL com gnome-keyring + secret-tool): login por QR, token salvo, e o `badges` seguinte retomou sem QR.
- Observacoes: a SteamKit2 3.5.0 quebrava ao desconectar por WebSocket (SteamRE/SteamKit#1656). Usar so TCP
  nao resolve: nesta rede a porta 27017 nao responde na maioria dos servidores (WSL e Windows). Atualizado
  para SteamKit2 4.0.0-Beta.3, que corrige o bug; login e saida limpos.

### 2. `badges` lista os mesmos jogos e quantidades de cartas do navegador

- Resultado (OK / FALHOU): OK (17/12/2026). 65 linhas lidas (1 pagina), 36 jogos com cartas, 156 cartas; conferido por amostragem no navegador.
- Diferencas encontradas: nenhuma. As linhas de evento (Winter Sale, Summer Collection, Steam Awards) aparecem com 0 cartas e sao ignoradas pelo planejador.

### 3. `idle multi 60`: o perfil mostra "Em jogo" e as horas dos jogos acumulando crescem cerca de 1 h

Nota (17/12/2026): a sessao do Dropkeeper nao define status de persona, entao o perfil continua mostrando o
status do cliente Steam do usuario ("Disponivel"), mesmo com jogos declarados. A carta do item 4 caiu assim,
entao "Em jogo" nao e criterio: o que vale e as horas subirem.

- Resultado (OK / FALHOU):
- Horas antes / depois:
- Observacoes:

### 4. `idle solo <jogo pronto> 120`: pelo menos uma carta cai

- Resultado (OK / FALHOU): OK (17/12/2026, pelo app no Windows em modo solo, em vez do probe).
- Jogo (appid): Sea of Thieves (1172620), 3,2 h jogadas no inicio.
- Cartas antes / depois: 6 / 5 (uma carta caiu entre 21:21 e 21:27).
- `NewItemsReceived` disparou? (sim / nao): nao (nenhuma releitura do jogo no log nesse intervalo). Seguir em frente: a releitura a cada 15 min cobre.

### 5. Durante o `idle solo`, abrir um jogo real no PC mostra o aviso da Steam; ao confirmar, o probe loga `PlayingBlocked=true`; ao fechar o jogo, `false`

- Resultado (OK / FALHOU):
- Observacoes:

## Gate

Se o item 3 ou o 4 falhar, parar o plano e avisar (alternativa: abordagem B com processos Steamworks).
Se o 4 passar mas `NewItemsReceived` nunca disparar, seguir em frente (o polling de 15 min cobre) e anotar aqui.

- Decisao (GO / NO-GO):
