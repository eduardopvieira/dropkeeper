# Dropkeeper

Aplicativo de bandeja (Windows e Linux) que farma as cartas colecionáveis da Steam dos jogos
que você já tem. Ele declara à Steam que você está "jogando" os jogos certos, sem abrir
processos de jogo e sem precisar do cliente Steam aberto, e consome muito pouca CPU.

## Como o login funciona

- O login é por **QR code**: você aprova no app **Steam Mobile**. O programa nunca vê nem
  pede a sua senha, e você nunca precisa copiar cookies.
- Só o token de sessão (refresh token) é guardado, e **sempre criptografado**: com DPAPI no
  Windows e com o Secret Service (chaveiro do GNOME ou KWallet) no Linux. Nada de token em
  texto puro, em disco ou em log.
- Você pode revogar o acesso a qualquer momento em **Steam Mobile > Dispositivos
  autorizados** (ou pelo botão "Sair da conta" do programa).

## Download e verificação

Baixe os arquivos da página **Releases** do repositório no GitHub: o executável da sua
plataforma (`Dropkeeper-<versão>-win-x64.exe` ou `Dropkeeper-<versão>-linux-x64`) e o
`SHA256SUMS.txt`. Não há instalador: é um único arquivo autocontido.

### Verificar o SHA-256

No **Linux**, na pasta dos downloads:

```
sha256sum -c SHA256SUMS.txt --ignore-missing
```

Deve imprimir `OK` para o arquivo baixado.

No **Windows** (PowerShell), calcule o hash e compare com a linha correspondente do
`SHA256SUMS.txt`:

```
Get-FileHash .\Dropkeeper-<versão>-win-x64.exe -Algorithm SHA256
```

### Aviso do Windows SmartScreen

O executável **não é assinado** (não há certificado de assinatura de código), então o
SmartScreen mostra "O Windows protegeu o seu PC" na primeira execução. Isso é esperado:
clique em **Mais informações** e depois em **Executar assim mesmo**. Confira o SHA-256
antes, se quiser ter certeza de que o arquivo é o publicado.

### Notas para Linux

- Torne o arquivo executável: `chmod +x Dropkeeper-<versão>-linux-x64`.
- O ícone de bandeja precisa de um host SNI/AppIndicator (no GNOME, a extensão
  **AppIndicator and KStatusNotifierItem Support**).
- O token é guardado no Secret Service via `secret-tool` (pacote **libsecret-tools**). Sem
  ele, o login não é salvo.

## Uso

- Ao abrir um jogo de verdade, o cliente Steam mostra o aviso de **"jogando em outro
  computador"**. Você confirma, o Dropkeeper pausa sozinho e retoma quando você fechar o jogo.
- O **X** da janela apenas esconde o programa na bandeja. Para encerrar, use **Sair** no menu
  da bandeja.
- No **GNOME**, o ícone de bandeja precisa da extensão **AppIndicator** (AppIndicator and
  KStatusNotifierItem Support).
- No **Linux**, é necessário o pacote **`libsecret-tools`** (fornece o `secret-tool`) para
  guardar o token. Sem Secret Service o programa não grava nada e pede o QR a cada abertura.

## Aviso de risco

Simular jogos abertos para obter cartas pode ir contra o **Acordo de Assinante da Steam**
(Steam Subscriber Agreement). Use por sua conta e risco; os autores não se responsabilizam
por qualquer ação da Valve sobre a sua conta.

## Privacidade

Nenhuma telemetria e nenhuma checagem de atualização. O programa só se comunica com a Steam.

## Créditos

Inspirado no **Idle Master** (e no Idle Master Extended). Este projeto é escrito do zero e
**não compartilha código** com eles. Os padrões de farm seguem os do ArchiSteamFarm.

## Licença

[MIT](LICENSE)
