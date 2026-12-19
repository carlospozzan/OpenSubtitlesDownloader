# OpenSubtitles Downloader 🎬

[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Platform-Windows-0078D6?logo=windows&logoColor=white)](https://www.microsoft.com/windows)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![PRs Welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](https://makeapullrequest.com)

**OpenSubtitles Downloader** é uma aplicação para Windows (.NET 8 Windows Forms + CLI) desenvolvida para automatizar e simplificar a busca e o download de legendas sincronizadas para seus vídeos, filmes e séries através da API oficial do [OpenSubtitles.com](https://www.opensubtitles.com/).

---

## 📌 Índice

- [Funcionalidades](#-funcionalidades)
- [Como Funciona a Correspondência (Matching)](#-como-funciona-a-correspondência-matching)
- [Pré-requisitos](#-pré-requisitos)
- [Instalação e Configuração](#-instalação-e-configuração)
- [Como Usar](#-como-usar)
  - [Interface Gráfica (GUI)](#interface-gráfica-gui)
  - [Linha de Comando (CLI)](#linha-de-comando-cli)
- [Configuração Avançada (`appsettings.json`)](#-configuração-avançada-appsettingsjson)
- [Tecnologias Utilizadas](#-tecnologias-utilizadas)
- [Estrutura do Projeto](#-estrutura-do-projeto)
- [Como Contribuir](#-como-contribuir)
- [Licença](#-licença)

---

## ✨ Funcionalidades

- 🖥️ **Interface Gráfica Intuitiva (GUI)**: Interface moderna em Dark Mode com suporte a navegação por diretório, exibição de detalhes das legendas (score, FPS, downloads, formato, idioma) e seleção múltipla.
- ⚡ **Modo Linha de Comando (CLI)**: Totalmente integrável a scripts de automação, agendadores de tarefas ou downloaders de torrents/mídia.
- 🎯 **Algoritmo Inteligente de Busca em Camadas**:
  1. **MovieHash Match**: Cálculo exato do hash do arquivo de vídeo para garantir 100% de sincronia quando disponível.
  2. **Correspondência por Episódio/Temporada**: Reconhecimento e parsing automático de séries (ex: `S01E02`, `1x02`).
  3. **Correspondência por Nome e Release**: Compara fonte (`BluRay`, `WEB`, `HDTV`, `DVD`), gravadora, framerate (FPS) e, com peso menor, resolução e codec (veja a [tabela de pontos](#-como-funciona-a-correspondência-matching)).
  4. **Fallback de Idioma**: Se configurado para Português (`pt-BR` / `pt-PT`) e nenhuma legenda for encontrada, busca automaticamente alternativas em Inglês (`en`).
- 🌐 **Segundo provedor: SubDL**: Com uma chave do [SubDL](https://subdl.com) configurada, toda busca consulta também o SubDL, e os resultados entram no mesmo ranking que os do OpenSubtitles (a coluna "Origem" mostra de onde veio cada legenda). Ajuda quando o OpenSubtitles não tem a legenda ou quando a cota diária dele acaba.
- 👂 **Preferência por legendas HI**: Escolha se legendas para deficientes auditivos (HI/SDH) devem ser evitadas, tratadas como as outras ou preferidas (opção "HI" na interface ou `HearingImpaired` na configuração).
- 🔤 **Legendas em UTF-8**: As legendas baixadas são gravadas em UTF-8, com acentos corretos em qualquer player.
- 🎞️ **Ignora extras**: Trailers, featurettes, cenas deletadas e samples (pastas e sufixos no padrão do Plex) não entram na busca.
- 📂 **Suporte a Legendas Locais**: Capacidade de escanear um diretório local com legendas já baixadas e reaproveitá-las caso haja compatibilidade com o vídeo.
- 🚫 **Prevenção de Buscas Redundantes**: Marcação inteligente com arquivo `.nosub` caso nenhuma legenda seja encontrada, evitando chamadas repetidas desnecessárias à API.
- 📝 **Logging Robusto**: Integração com Serilog registrando informações e diagnósticos tanto no console quanto em arquivos de log (`logs/opensubtitles.log`).

---

## 🔍 Como Funciona a Correspondência (Matching)

Para encontrar a legenda ideal com máxima precisão de sincronia:

1. **Hash do Vídeo**: Utiliza o algoritmo proprietário do OpenSubtitles (lendo os primeiros e últimos 64KB do arquivo binário).
2. **Taxa de Quadros (FPS)**: Extrai dinamicamente a taxa de quadros (FPS) do contêiner de vídeo através da Shell do Windows (`Shell.Application`).
3. **Pontuação por Tags de Release**: O `SubtitleMatcher` compara o nome do vídeo com o release e os nomes de arquivo de cada legenda. A sincronia depende do corte e do FPS, não da resolução ou do codec, e os pesos seguem isso:

   | Critério | Pontos |
   | :--- | :--- |
   | FPS igual (diferença < 0,01) / diferente (≥ 0,1) | +30 / −25 (entre os dois, 0: 23,976 e 24 não contam como iguais) |
   | Mesma gravadora (release group; também procurada nos comentários) | +35 |
   | Mesma fonte (BluRay, WEB, HDTV, DVD) | +25 |
   | Fonte diferente: BluRay vs WEB / envolvendo HDTV ou DVD | −10 / −20 |
   | Mesma resolução / mesmo codec | +5 / +5 |
   | Cada tag extra igual (`amzn`, `nf`, `ddp`, `proper`…) | +5 |
   | Serviços de streaming diferentes (ex.: AMZN vs NF) | −3 |
   | Título do episódio confere / não confere | +20 / −40 |
   | Ano do filme igual / diferente (> 1) | +15 / −30 |
   | Só partes estrangeiras / tradução automática ou por IA | −50 / −25 |
   | Legenda HI (deficientes auditivos), conforme a opção "HI" | −5 / 0 / +5 |
   | Uploader confiável | +5 |
   | Popularidade: `2 × log10(downloads)`, no máximo | +10 |

   Uma legenda que cita várias fontes ou resoluções (ex.: "WEB-DL / BluRay", ou um arquivo por release) ganha o ponto se qualquer uma bater com a do vídeo. Os comentários da legenda não contam para fonte, resolução e codec, porque costumam dizer coisas como "não serve para WEB".
   Se o nome do arquivo traz o título do episódio e o OpenSubtitles usa outra numeração (ordem do DVD vs ordem de exibição, episódios duplos), o app lista a temporada e escolhe o episódio pelo título.
4. **Priorização**: Resultados são ordenados prioritariamente por:
   - Match de Hash direto (sempre no topo);
   - Score (as legendas locais começam com 100, mais 10 por tag de release em comum com o vídeo, por isso costumam ficar acima das do site);
   - Em caso de empate: downloads recentes, downloads totais e, por fim, nota dos usuários.

   Na interface, a melhor legenda já vem marcada quando há match de hash ou quando o score dela é positivo (e ela não tem só partes estrangeiras).

---

## 📋 Pré-requisitos

- **Sistema Operacional**: Windows 10 (build 17763.0 ou superior) / Windows 11
- **Runtime**: [.NET 8.0 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (ou [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) para desenvolvimento e compilação)
- **API Key do OpenSubtitles**: Uma conta registrada e uma API Key gerada no [OpenSubtitles.com API Consumers](https://www.opensubtitles.com/users/api_consumers).
- **API Key do SubDL** (opcional): crie uma conta em [subdl.com](https://subdl.com) e gere a chave na área de API da sua conta. Sem ela, o app usa só o OpenSubtitles.

---

## 🚀 Instalação e Configuração

### 1. Clonar o Repositório
```bash
git clone https://github.com/seu-usuario/OpenSubtitlesDownloader.git
cd OpenSubtitlesDownloader
```

### 2. Configurar a Chave de API
Abra o arquivo `appsettings.json` na raiz da aplicação e insira sua chave:

```json
{
  "OpenSubtitles": {
    "ApiKey": "SUA_API_KEY_AQUI",
    "Username": "",
    "Password": "",
    "Language": "pt-BR",
    "DefaultPath": "C:\\Videos",
    "LocalSubtitlesPath": "C:\\MinhasLegendas",
    "HearingImpaired": "Avoid",
    "UserAgent": "OpenSubtitlesDownloader v1.0"
  },
  "SubDL": {
    "ApiKey": "SUA_API_KEY_DO_SUBDL"
  }
}
```

Para não versionar as chaves, coloque-as no arquivo `OpenSubtitlesDownloader.json`, ao lado do executável: ele tem a mesma estrutura e sobrepõe o `appsettings.json`.

### 3. Compilar a Aplicação
Execute via CLI do .NET:
```bash
dotnet build -c Release
```
Ou publique como executável independente:
```bash
dotnet publish -c Release -r win-x64 --self-contained false
```

---

## 💻 Como Usar

### Interface Gráfica (GUI)

Para abrir a interface gráfica, execute a aplicação sem argumentos:

```bash
OpenSubtitlesDownloader.exe
```

1. **Selecione a Pasta**: Digite o caminho, clique em **Procurar…** ou arraste uma pasta para a janela.
2. **Defina o Idioma**: Escolha em **Idioma** (`pt-BR`, `pt-PT`, `en`, `es`, `fr`, `it`, `de`). Trocar o idioma descarta os resultados anteriores.
3. **Preferência HI**: Em **HI**, escolha **Evitar** (−5 pontos), **Indiferente** ou **Preferir** (+5 pontos) para legendas para deficientes auditivos. Vale para as próximas buscas.
4. **Buscar**: Clique em **Buscar legendas** (ou Enter). O app lista os vídeos da pasta e subpastas e busca as legendas de cada um. Vídeos que já têm `<video>.<idioma>.srt` ou um marcador `.nosub` são pulados. Clique de novo para cancelar.
5. **Ver Legendas**: Clique em um vídeo na lista à esquerda para ver as legendas encontradas à direita, com score, origem (HASH, OpenSubtitles, SubDL ou LOCAL), downloads, nota, FPS e avisos (IA, HI, Parcial).
6. **Download**: Marque as legendas (ou use **Marcar todas** / **Desmarcar todas**) e clique em **Baixar selecionadas**. A primeira é salva ao lado do vídeo como `video.pt-BR.srt`, e as seguintes como `video.pt-BR.1.srt`, `video.pt-BR.2.srt`…

Outros comandos:
- **Limpar .nosub**: apaga os marcadores `.nosub` e busca esses vídeos de novo.
- **Apagar legendas**: apaga todas as legendas `.srt` e marcadores `.nosub` da pasta e subpastas.
- **Duplo clique** ou botão direito → **Buscar novamente**: refaz a busca de um vídeo. O menu também tem **Abrir pasta no Explorer**.

---

### Linha de Comando (CLI)

Você pode rodar o OpenSubtitles Downloader em modo batch/headless fornecendo o parâmetro `-f` / `--file`.

No modo CLI, para cada vídeo o app:
- pula o vídeo se já existir `<video>.<idioma>.srt` ou `<video>.<idioma>.nosub`;
- baixa as 5 melhores legendas (`video.pt-BR.srt`, `video.pt-BR.1.srt`, …);
- grava um `.nosub` quando nada foi encontrado e não houve erro de API.

A preferência HI vem de `HearingImpaired` na configuração.

#### Sintaxe:
```bash
OpenSubtitlesDownloader.exe -f <caminho_arquivo_ou_pasta> [-l <idioma>]
```

#### Exemplos:

- **Escanear uma pasta inteira (com busca recursiva):**
  ```bash
  OpenSubtitlesDownloader.exe -f "D:\Filmes" -l pt-BR
  ```

- **Escanear o diretório atual:**
  ```bash
  OpenSubtitlesDownloader.exe -f .
  ```

- **Baixar legenda para um arquivo específico:**
  ```bash
  OpenSubtitlesDownloader.exe -f "D:\Series\Breaking.Bad.S01E01.720p.mkv" -l en
  ```

---

## ⚙️ Configuração Avançada (`appsettings.json`)

| Parâmetro | Tipo | Descrição |
| :--- | :--- | :--- |
| `ApiKey` | `string` | Sua chave de API de consumidor do OpenSubtitles.com. |
| `Username` | `string` | Reservado para login de conta VIP; ainda não é usado. |
| `Password` | `string` | Reservado para login de conta VIP; ainda não é usado. |
| `Language` | `string` | Código de idioma padrão (ex: `pt-BR`, `en`, `es`, `fr`). |
| `DefaultPath` | `string` | Caminho pré-carregado no campo de pasta da interface gráfica. |
| `LocalSubtitlesPath` | `string` | (Opcional) Diretório local com legendas `.srt` já existentes, varrido com subpastas. Vazio = pasta `LocalSubtitles` ao lado do executável, se existir. |
| `HearingImpaired` | `string` | Como pontuar legendas para deficientes auditivos (HI/SDH): `Avoid` (padrão, −5), `Neutral` (0) ou `Prefer` (+5). Na interface gráfica, a opção "HI" muda isso para as próximas buscas. |
| `UserAgent` | `string` | Identificador da aplicação enviado nos headers da API do OpenSubtitles (e do SubDL). |
| `SubDL:ApiKey` | `string` | (Opcional) Chave da API do SubDL. Vazia = SubDL desligado. |

**Sobre o SubDL:**
- O idioma é convertido para o código do SubDL (`pt-BR` → `BR_PT`, `pt`/`pt-PT` → `PT`, `en` → `EN`).
- Episódios são buscados por nome + temporada + episódio; filmes, pelo ID do IMDb (quando há um `tt…` no nome do arquivo ou da pasta) ou por nome + ano. Pacotes de temporada inteira são ignorados.
- O SubDL entrega um ZIP: o app extrai o `.srt` (para episódios, o do `SxxEyy` certo) e grava em UTF-8, com o mesmo nome `<video>.<idioma>.srt`.
- Se o OpenSubtitles ou o SubDL der erro, o arquivo `.nosub` não é criado, para o vídeo ser buscado de novo na próxima execução.
- Se o SubDL responder com limite de uso (HTTP 429), ele deixa de ser consultado até o fim da execução.

---

## 🛠️ Tecnologias Utilizadas

- **Linguagem & Runtime**: [C# 12 / .NET 8.0 (Windows)](https://learn.microsoft.com/dotnet/)
- **UI Framework**: Windows Forms (WinForms) estilizado
- **Comunicação REST**: [RestSharp](https://restsharp.dev/)
- **Argument Parsing**: [CommandLineParser](https://github.com/commandlineparser/commandline)
- **Injeção de Dependência & Configuração**: `Microsoft.Extensions.Hosting`, `Microsoft.Extensions.Configuration`
- **Logging**: [Serilog](https://serilog.net/) (com sinks de Console e Rolling File)

---

## 📁 Estrutura do Projeto

```text
OpenSubtitlesDownloader/
├── Models/
│   ├── ApiModels.cs             # Modelos de dados e DTOs da API v1 do OpenSubtitles
│   └── TolerantJsonConverters.cs # Aceita null em campos booleanos e numéricos da API
├── Services/
│   ├── HashCalculator.cs        # Cálculo do MovieHash proprietário do OpenSubtitles
│   ├── MediaLibrary.cs          # Lista os vídeos de uma pasta, ignorando extras e samples
│   ├── OpenSubtitlesService.cs  # Cliente HTTP para a API REST do OpenSubtitles
│   ├── SubDlService.cs          # Cliente da API do SubDL (busca, ZIP, conversão para UTF-8)
│   ├── SubtitleDownloaderService.cs # Orquestrador de busca, fallback e download
│   └── SubtitleMatcher.cs       # Parsing do nome, filtro e pontuação (fonte, gravadora, FPS, HI…)
├── MainForm.cs                  # Interface Gráfica Windows Forms
├── Program.cs                   # Ponto de entrada, configuração do Host e suporte a CLI
├── appsettings.json             # Arquivo de configuração da aplicação
└── OpenSubtitlesDownloader.csproj # Configurações de build e dependências NuGet
```

---

## 🤝 Como Contribuir

Contribuições são muito bem-vindas! Se você deseja colaborar com melhorias, correções de bugs ou novas funcionalidades, siga as etapas abaixo:

1. **Faça um Fork** do projeto.
2. **Crie uma Branch** para sua modificação:
   ```bash
   git checkout -b feature/minha-nova-funcionalidade
   ```
3. **Faça o Commit** das suas alterações com mensagens claras e semânticas:
   ```bash
   git commit -m "feat: adiciona suporte a novos formatos de arquivo de legenda"
   ```
4. **Envie para o seu repositório remoto (Push)**:
   ```bash
   git push origin feature/minha-nova-funcionalidade
   ```
5. **Abra um Pull Request (PR)** explicando detalhadamente as mudanças e o motivo da implementação.

### Ideias para Contribuição
- [ ] Suporte a download de múltiplos idiomas simultaneamente via GUI
- [ ] Suporte a login de usuário para contas VIP (aumentando o limite diário de downloads da API)
- [ ] Salvar entre execuções as escolhas da interface (idioma, preferência HI)
- [ ] Suporte a sincronização/deslocamento de tempo (time shift) nos arquivos `.srt`

---

## 📄 Licença

Distribuído sob a licença **MIT**. Consulte o arquivo `LICENSE` para mais detalhes.

---

<p align="center">
  Desenvolvido com dedicação para a comunidade open-source. Deixe uma ⭐️ se este projeto foi útil para você!
</p>
