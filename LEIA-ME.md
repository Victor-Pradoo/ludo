# Ludo

Launcher de jogos para usar no sofá, com controle. É feito para ficar de fundo no Windows: aperte o botão **Xbox** ou o botão **PS** (DualSense, DualSense Edge, DualShock 4) e ele aparece por cima de tudo, inclusive de um jogo aberto.

## Instalar

1. Baixe o **`Ludo-Setup-<versão>.exe`** na [versão mais recente](https://github.com/Victor-Pradoo/ludo/releases/latest).
2. Execute. Ele instala só para o seu usuário, então não pede administrador, e já leva o .NET junto: não precisa baixar mais nada.
3. Deixe marcado **"Iniciar o Ludo com o Windows"** para ele ficar em segundo plano, perto do relógio, e abrir com o botão Xbox ou PS. Dá para ligar e desligar depois em **Configurações**.

Se aparecer **"O Windows protegeu o computador"** (o instalador não é assinado digitalmente), clique em **Mais informações** e depois em **Executar assim mesmo**.

**Atualizar:** rode o instalador novo por cima. Seus jogos e configurações continuam.

**Desinstalar:** Configurações do Windows > **Aplicativos > Aplicativos instalados > Ludo > Desinstalar**. O desinstalador tira o programa, os atalhos e o início com o Windows, e pergunta se você quer apagar também a biblioteca do Ludo (lista de jogos, capas baixadas e configurações, em `%APPDATA%\Ludo`). Os jogos em si e a pasta `Documentos\Ludo\Biblioteca` nunca são apagados.

Precisa do Windows 10 (1809 ou mais novo) ou 11, 64 bits, e do Microsoft Edge WebView2 Runtime, que já vem no Windows 11. O instalador avisa se ele estiver faltando.

### A partir do código

Com o .NET 10 SDK instalado, dentro da pasta do projeto:

```powershell
powershell -ExecutionPolicy Bypass -File .\instalar.ps1 -IniciarComWindows
```

Para gerar o instalador (precisa do Inno Setup 6: `winget install JRSoftware.InnoSetup`):

```powershell
powershell -ExecutionPolicy Bypass -File .\installer\build.ps1
```

Para publicar uma versão nova no GitHub, mude o `<Version>` no `Ludo.csproj` e envie uma tag (`git tag v1.1.0` e `git push origin v1.1.0`). O GitHub Actions gera o instalador e cria a release sozinho.

**Importante:** o Windows abre a Xbox Game Bar quando você aperta o botão Xbox. Em **Configurações > Controle e sistema**, ligue "Botão Xbox não abre a Game Bar" para ficar só o Ludo.

## Como colocar jogos

Qualquer arquivo serve: `.exe`, atalho `.lnk`, atalho da Steam/Epic `.url`, ROM, `.bat`, ou a pasta inteira do jogo.

- **Arraste** os arquivos para a tela do Ludo; ou
- **Menu > Adicionar arquivos / Adicionar pasta de jogo**; ou
- **Coloque na pasta da biblioteca** (`Documentos\Ludo\Biblioteca`, dá para adicionar outras). O Ludo vigia essas pastas: o que entrar aparece, o que sair some.

### Procurar jogos no PC

O jeito mais rápido de encher a estante: **Menu > Procurar jogos no PC**. Também é o botão principal com a estante vazia e fica em Configurações.

1. Escolha onde procurar. O Ludo sugere as bibliotecas da Steam e pastas de jogos que encontrar, e lista cada disco. **Procurar um disco inteiro pode levar vários minutos**: quando der, marque só os lugares onde seus jogos estão concentrados.
2. O Ludo percorre as pastas e reconhece os jogos pelos arquivos que eles têm: instalações da Steam, GOG, Epic e do app Xbox, jogos feitos na Unity, Unreal Engine, Godot, GameMaker, Ren'Py ou RPG Maker, ports de console com dados `.otr`/`.o2r` e jogos que usam os serviços online da Steam, do GOG Galaxy ou da Epic. Ele não entra nas pastas de um jogo já reconhecido e pula as pastas do sistema.
3. Confira a lista. Os jogos reconhecidos vêm marcados. Programas que *talvez* sejam jogos (têm bibliotecas usadas por jogos, como a SDL; muitas vezes são emuladores) aparecem à parte, desmarcados.
4. **Adicionar** cria um atalho para cada jogo marcado na pasta da biblioteca, e o Ludo identifica e busca a capa como faz com qualquer jogo.

Os jogos desmarcados não são sugeridos de novo (Configurações > **Voltar a sugerir jogos recusados** desfaz isso). Jogos que já estão na estante, inclusive os que você tirou dela, nunca entram duas vezes.

**Procura automática:** deixe ligado **"Procurar jogos novos nesses lugares sozinho"** e o Ludo confere os mesmos lugares a cada poucas horas, em segundo plano e nunca com um jogo aberto. Os jogos novos aparecem na estante sozinhos, com um aviso. Só entram sozinhos os jogos reconhecidos, nunca os "talvez". Dá para desligar em **Configurações > Procurar jogos**.

## Identificação automática e capas

Quando um arquivo entra, o Ludo descobre qual jogo é olhando os arquivos do próprio jogo, nesta ordem:

1. Manifesto da biblioteca Steam (`steamapps\appmanifest_*.acf`), `steam_appid.txt`, dados do GOG (`goggame-*.info`) e manifestos da Epic
2. Nome do atalho
3. Nome da pasta, se você adicionou a pasta do jogo
4. ROMs: nome do arquivo ou, se for algo como `rom1.z64`, o título gravado no cabeçalho (N64, SNES, GB/GBC/GBA, DS, Mega Drive, GameCube/Wii)
5. Executável: nome do arquivo, depois nome do produto gravado no `.exe`, depois o nome da pasta

Depois busca a arte (capa vertical, fundo e logotipo) na Steam e no SteamGridDB, e extrai o ícone do executável. Sem arte encontrada, o Ludo monta uma capa com o ícone e a cor do jogo.

**Para jogos fora da Steam** (emuladores, ports como o Ship of Harkinian, indies), crie uma chave grátis em steamgriddb.com (Preferences > API) e cole em **Configurações > Capas**. Com ela, `The Zelda ocarina of time.exe` vira "The Legend of Zelda: Ocarina of Time" com capa, fundo e logo.

**Capa própria:** coloque uma imagem com o mesmo nome do arquivo ao lado dele (`Zelda.exe` + `Zelda.png`). Ou, numa pasta de jogo, um `capa.png`/`cover.jpg`.

### Tela de associação

No jogo selecionado aperte **Y** (Xbox), **triângulo** (PS) ou **I** (teclado). Ali você:

- vê de onde veio a identificação;
- busca outro nome e escolhe o jogo certo na lista (baixa capa, fundo e logotipo na hora);
- escolhe cada imagem entre as opções, ou usa uma imagem do PC;
- define com que programa o jogo abre e argumentos extras.

### Associações de arquivos (emuladores)

Em **Configurações > Associações de arquivos**, diga qual programa abre cada extensão. Exemplo: `.z64 .n64 .v64` abrem com `Project64.exe`, argumentos `"{file}"`. Para o RetroArch: `-L "C:\RetroArch\cores\mupen64plus_next_libretro.dll" "{file}"`.

## Controles

| Ação | Xbox | PlayStation | Teclado |
|---|---|---|---|
| Abrir o Ludo / voltar ao jogo | botão Xbox | botão PS | |
| Jogar / selecionar | A | ✕ | Enter |
| Voltar | B | ○ | Esc |
| Associar | Y | △ | I |
| Favoritar | X | □ | F |
| Menu | ☰ | Options | M |
| Trocar aba | LB / RB | L1 / R1 | Q / E |
| Configurações | ⧉ (View) | Create | |
| Tela cheia | | | F11 |

### Fechar o jogo pelo controle

Para jogos sem opção de sair (muitos ports, por exemplo): **segure ⧉ View + ☰ Menu** (no PlayStation, **Create + Options**) por um segundo e meio. O Ludo pede para o jogo fechar, o que dá chance de ele gravar o progresso. Se o jogo não fechar em 4 segundos, o Ludo o encerra à força e volta para a prateleira.

Em Configurações > Fechar o jogo pelo controle dá para trocar a combinação:

- **View + Menu** (padrão)
- **LB + RB + View + Menu**: mais difícil de apertar sem querer, para jogos que já usam View + Menu
- **Segurar o botão Xbox / PS**: o Ludo aparece ao apertar e, se você continuar segurando, o jogo fecha
- **Desligado**

A combinação só fecha jogos que o Ludo abriu. Ela nunca fecha outro programa que esteja na tela.

## Deixar do seu jeito

- **Configurações > Aparência**: quatro temas (Noite, Fliperama, Preto total para TVs OLED, Giz claro), cor adaptativa (a interface pega a cor da capa selecionada), cor de destaque, logotipos e sons.
- **Editar CSS personalizado** abre `%APPDATA%\Ludo\custom.css`. Tudo nele vence o tema. Use F5 para recarregar e F12 para inspecionar os elementos. As variáveis principais: `--bg`, `--bg-2`, `--ink`, `--ink-2`, `--accent`, `--font-display`, `--cover-radius`, `--cover-w`.
- A interface inteira está em `web\` (HTML, CSS e JS) se quiser mexer mais fundo.

## Onde ficam os dados

- Biblioteca, configurações, imagens e log: `%APPDATA%\Ludo`
- Pasta da biblioteca padrão: `Documentos\Ludo\Biblioteca`

## Como funciona por dentro

- `Input\ControllerService.cs`: lê controles Xbox pelo XInput (inclusive o botão Guide, pela função não documentada `XInputGetStateEx`) e controles Sony direto pelo HID (USB e Bluetooth), mesmo com o Ludo em segundo plano.
- `Library\Identifier.cs`: identificação dos jogos. `Library\ArtService.cs`: Steam, SteamGridDB, ícones e cor dominante.
- `Library\GameRunner.cs`: abre o jogo, acompanha o processo (inclusive jogos que abrem por um launcher) e soma o tempo de jogo.
- `MainForm.cs`: janela, ícone da bandeja e a ponte com a interface web (WebView2).
