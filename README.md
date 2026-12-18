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
  3. **Correspondência por Nome e Release**: Análise de tags de qualidade (`1080p`, `720p`, `BluRay`, `WEBRip`, `x264`, `HEVC`, etc.) e framerate (FPS).
  4. **Fallback de Idioma**: Se configurado para Português (`pt-BR` / `pt-PT`) e nenhuma legenda for encontrada, busca automaticamente alternativas em Inglês (`en`).
- 🌐 **Segundo provedor: SubDL**: Com uma chave do [SubDL](https://subdl.com) configurada, toda busca consulta também o SubDL, e os resultados entram no mesmo ranking que os do OpenSubtitles (a coluna "Origem" mostra de onde veio cada legenda). Ajuda quando o OpenSubtitles não tem a legenda ou quando a cota diária dele acaba.
- 📂 **Suporte a Legendas Locais**: Capacidade de escanear um diretório local com legendas já baixadas e reaproveitá-las caso haja compatibilidade com o vídeo.
- 🚫 **Prevenção de Buscas Redundantes**: Marcação inteligente com arquivo `.nosub` caso nenhuma legenda seja encontrada, evitando chamadas repetidas desnecessárias à API.
- 📝 **Logging Robusto**: Integração com Serilog registrando informações e diagnósticos tanto no console quanto em arquivos de log (`logs/opensubtitles.log`).

---

## 🔍 Como Funciona a Correspondência (Matching)

Para encontrar a legenda ideal com máxima precisão de sincronia:

1. **Hash do Vídeo**: Utiliza o algoritmo proprietário do OpenSubtitles (lendo os primeiros e últimos 64KB do arquivo binário).
2. **Taxa de Quadros (FPS)**: Extrai dinamicamente a taxa de quadros (FPS) do contêiner de vídeo através da Shell do Windows (`Shell.Application`).
3. **Pontuação por Tags de Release**: O `SubtitleMatcher` pontua palavras-chave do nome do arquivo (como `PSA`, `RARBG`, `YTS`, `1080p`, `DDP5.1`) ponderando similaridade.
4. **Priorização**: Resultados são ordenados prioritariamente por:
   - Match de Hash direto;
   - Score de similaridade de release;
   - Número de downloads;
   - Avaliação dos usuários no OpenSubtitles.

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

1. **Selecione a Pasta**: Informe o diretório contendo seus vídeos ou clique em **Browse...**.
2. **Defina o Idioma**: Selecione o idioma padrão desejado (`pt-BR`, `en`, `es`, etc.).
3. **Escanear**: Clique em **Scan Directory** para listar os vídeos (`.mp4`, `.mkv`, `.avi`, etc.).
4. **Ver Legendas**: Clique em qualquer vídeo na lista à esquerda para carregar as melhores legendas encontradas à direita.
5. **Download**: Marque as legendas desejadas e clique em **Download Selected**. As legendas serão salvas no mesmo diretório do arquivo de vídeo com o sufixo correspondente (ex: `video.pt-BR.srt`).

---

### Linha de Comando (CLI)

Você pode rodar o OpenSubtitles Downloader em modo batch/headless fornecendo o parâmetro `-f` / `--file`.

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
| `Username` | `string` | (Opcional) Usuário para autenticação caso necessite de downloads VIP. |
| `Password` | `string` | (Opcional) Senha da conta OpenSubtitles. |
| `Language` | `string` | Código de idioma padrão (ex: `pt-BR`, `en`, `es`, `fr`). |
| `DefaultPath` | `string` | Caminho pré-carregado no campo de pasta da interface gráfica. |
| `LocalSubtitlesPath` | `string` | (Opcional) Diretório local com legendas já existentes para busca local prioritária. |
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
│   └── ApiModels.cs             # Modelos de dados e DTOs da API v1 do OpenSubtitles
├── Services/
│   ├── HashCalculator.cs        # Cálculo do MovieHash proprietário do OpenSubtitles
│   ├── OpenSubtitlesService.cs  # Cliente HTTP para a API REST do OpenSubtitles
│   ├── SubDlService.cs          # Cliente da API do SubDL (busca, ZIP, conversão para UTF-8)
│   ├── SubtitleDownloaderService.cs # Orquestrador de busca, fallback e download
│   └── SubtitleMatcher.cs       # Algoritmo de scoring, regex de séries e matching por FPS/release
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
- [ ] Conversão automática de codificação de caracteres (UTF-8, Windows-1252, etc.)
- [ ] Suporte a sincronização/deslocamento de tempo (time shift) nos arquivos `.srt`

---

## 📄 Licença

Distribuído sob a licença **MIT**. Consulte o arquivo `LICENSE` para mais detalhes.

---

<p align="center">
  Desenvolvido com dedicação para a comunidade open-source. Deixe uma ⭐️ se este projeto foi útil para você!
</p>
