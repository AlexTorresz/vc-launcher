# GTA VI Launcher · v1.4.3

Launcher não oficial para Windows x64. Abra **GTA VI Launcher.exe** e selecione quem vai jogar no cabeçalho. Depois de selecionar um perfil, **Criar atalho** coloca um atalho com perfil fixo na Área de Trabalho. Os atalhos iniciam **GTA VI.exe** diretamente. Mantenha os dois executáveis na mesma pasta.

## Configuração

1. Em **Configurações**, selecione `Clancy Launcher.exe` e `game_scarlett_master.exe`. O launcher localiza o runtime `bin\clancy.exe` dentro do pacote do Clancy. Caminhos para `clancy.exe` de versões anteriores continuam válidos. Se o runtime estiver ausente, confira o **Status** na aba **Jogo** do Clancy ou extraia o pacote completo. Selecione o mesmo perfil de console que já usa no Clancy.
2. Aponte **Pasta data do Clancy** para a pasta que contém `7952987A\saves`. Ao criar seu perfil, marque **Usar meus saves existentes do Clancy**. Confira o caminho se houver mais de uma instalação.
3. Crie o segundo perfil sem marcar essa opção. Ele começa com saves próprios e, quando disponível, uma cópia de `settings.ini`. O cache permanece compartilhado e local.
4. Em **Configurações → Abrir pasta de imagens**, coloque a logo vertical em `logo.png` (preferencialmente com transparência). Para personalizar o fundo, coloque imagens como `background1.png`, `background2.png` e `background3.png` em `assets/backgrounds` (1920×1080, 16:9). Os fundos alternam em ordem numérica a cada 50 segundos, com uma transição suave. Com uma imagem, o fundo fica fixo. Sem imagens válidas na pasta, o launcher usa `assets/background.jpg` ou o fundo integrado.
5. Coloque as fotos disponíveis em `assets/profiles` com nomes como `pfp-1.png`, `pfp-2.png` e `pfp-3.png`. O launcher lista os arquivos válidos em ordem numérica em **Criar perfil**. A foto padrão é `pfp-1.png`, com um ícone de pessoa quando o arquivo estiver indisponível. O pacote mantém essas pastas vazias para que você adicione as suas imagens.
6. Para personalizar o ícone da janela e dos atalhos, coloque um ICO em `assets/icons/launcher.ico`. Use **Criar atalho** novamente para atualizar um atalho existente.
7. Selecione um perfil e clique em **Editar perfil** para trocar o nome ou a foto. Os atalhos existentes continuam abrindo o mesmo perfil.

O launcher consulta a prévia `--dry-run` do Clancy 1.8.4 a cada sessão para importar as opções de execução, incluindo console, resolução, tela cheia, FSR e XeSS. O perfil escolhido continua definindo a pasta de saves. Guarde os ajustes no seu launcher do Clancy antes de jogar. Ajustes sem equivalente por variável de ambiente no perfil que usa a pasta original, como VSync, vêm do arquivo de opções já gravado pelo próprio Clancy. Ajustes de driver e preparação de dependências são feitos no Clancy.

## Tempo de jogo, Discord e notícias

- O perfil mostra o total de jogo, a duração da última sessão e o horário em que ela terminou. O tempo é contado desde a detecção da janela do jogo hospedada pelo Clancy até a saída do processo. Sessões pela interface e pelo atalho usam o mesmo histórico, armazenado em `%LOCALAPPDATA%\GTA VI Launcher\play-history`.
- Para ativar o **Rich Presence**, crie uma aplicação no [Discord Developer Portal](https://discord.com/developers/applications), copie o **Application ID**, cole em **Configurações** e marque **Mostrar atividade no Discord**. Com o Discord desktop aberto, a atividade mostra o tempo decorrido. O nome do perfil fica privado.
- A Hero mostra três notícias em destaque da página oficial de GTA VI, com as capas fornecidas pelos próprios artigos do Newswire. Os últimos cards e suas capas ficam no cache local para uso offline. O botão **Abrir Newswire** abre a lista oficial de GTA VI no navegador.

## Backup no Google Drive

Escolha em **Configurações** uma pasta do **Meu Drive** gerenciada pelo Drive para computador. O modo espelhado permite gravar o backup com o PC offline. No modo streaming, o Drive para computador precisa estar disponível para gravar na unidade virtual.

- Os dois executáveis fazem backup de `saves` e `storage` antes de abrir o jogo e após seu encerramento. Uma sessão sem alterações reutiliza o backup mais recente.
- Perfis novos, ZIPs locais e logs ficam em `%LOCALAPPDATA%\GTA VI Launcher`. Assim, a pasta dos executáveis pode ficar no OneDrive sem sincronizar os saves ativos. O launcher copia o ZIP para `GTA VI Saves\ID-do-perfil` no destino escolhido e confere o SHA-256 da cópia. Se o destino estiver inacessível, **Fazer backup** tenta enviar novamente os arquivos locais.
- A confirmação de gravação na pasta do Drive é local. Para testar o ciclo completo, aguarde o upload, abra [Google Drive](https://drive.google.com/), baixe o mesmo ZIP pelo navegador para Downloads e escolha **Verificar cópia baixada**. Use o nome original do arquivo.
- Para recuperar um ZIP, selecione seu perfil e **Restaurar backup**. O launcher valida o perfil, o conteúdo e o SHA-256 de cada arquivo. A restauração só passa a ser usada depois de gravar todos os arquivos em uma pasta nova. Os dados anteriores permanecem na pasta original. Guarde também `config\settings.json` em local privado, pois ele contém os IDs usados para associar os backups.

Os perfis separam o progresso dentro da mesma conta do Windows. Quem tem acesso à conta também tem acesso às pastas e aos backups. Os arquivos do Drive seguem as permissões da pasta escolhida. A V1 mantém o histórico local sem exclusão automática.

## Compilar e testar

Com o SDK do .NET 10.

```powershell
dotnet build
dotnet run --project tests/Launcher.Core.Tests
.\scripts\Publish.ps1
```

O script gera os executáveis portáteis em `dist`. Referências: [Clancy 1.8.4](https://github.com/ka1qux/clancy-larp/blob/v1.8.4/docs/environment-variables.md), [streaming e espelhamento do Drive](https://support.google.com/drive/answer/13401938?hl=pt-BR).
