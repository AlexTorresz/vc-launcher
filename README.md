# GTA VI Launcher · v1.5.3

Launcher não oficial para Windows x64. Abra **GTA VI Launcher.exe** e selecione quem vai jogar no cabeçalho. Depois de selecionar um perfil, **Criar atalho** coloca um atalho com perfil fixo na Área de Trabalho. Os atalhos iniciam **GTA VI.exe** diretamente. Mantenha os dois executáveis na mesma pasta.

## Configuração

1. Em **Configurações**, selecione a pasta do Clancy (a que contém `Clancy Launcher.exe`) e o arquivo `game_scarlett_master.exe`. O launcher encontra o runtime em `bin` e as pastas `data` e `cache` a partir dela, inclusive se tiverem sido movidas pelo Clancy Launcher, e mostra os caminhos encontrados. Pastas próprias já configuradas em versões anteriores são mantidas. Se o runtime estiver ausente, confira o Clancy Launcher ou extraia o pacote completo.
2. Ao criar seu perfil, marque **Usar meus saves existentes do Clancy**. Confira antes, em **Configurações**, se o caminho de saves mostrado é o da instalação que você usa.
3. Crie o segundo perfil sem marcar essa opção. Ele começa com saves próprios e, quando disponível, uma cópia de `settings.ini`. O cache permanece compartilhado e local.
4. Em **Configurações → Abrir pasta de imagens**, coloque a logo vertical em `logo.png` (preferencialmente com transparência). Para personalizar o fundo, coloque imagens como `background1.png`, `background2.png` e `background3.png` em `assets/backgrounds` (1920×1080, 16:9). Os fundos alternam em ordem numérica a cada 50 segundos, com uma transição suave. Com uma imagem, o fundo fica fixo. Sem imagens válidas na pasta, o launcher usa `assets/background.jpg` ou o fundo integrado.
5. Coloque as fotos disponíveis em `assets/profiles` com nomes como `pfp-1.png`, `pfp-2.png` e `pfp-3.png`. O launcher lista os arquivos válidos em ordem numérica em **Criar perfil**. A foto padrão é `pfp-1.png`, com um ícone de pessoa quando o arquivo estiver indisponível. O pacote mantém essas pastas vazias para que você adicione as suas imagens.
6. Para personalizar o ícone da janela e dos atalhos, coloque um ICO em `assets/icons/launcher.ico`. Use **Criar atalho** novamente para atualizar um atalho existente.
7. Selecione um perfil e clique em **Editar perfil** para trocar o nome ou a foto. Os atalhos existentes continuam abrindo o mesmo perfil.

O launcher consulta a prévia `--dry-run` do Clancy a cada sessão para importar as opções de execução, incluindo motor, console, resolução, tela cheia, FSR e XeSS. O perfil escolhido continua definindo a pasta de saves. Guarde os ajustes no seu launcher do Clancy antes de jogar. Ajustes sem equivalente por variável de ambiente no perfil que usa a pasta original, como VSync, vêm do arquivo de opções já gravado pelo próprio Clancy. Ajustes de driver e preparação de dependências são feitos no Clancy.

Os dois motores do Clancy 3 são aceitos, conforme a opção **Motor** na aba **Início** do Clancy Launcher. No **Normal**, o jogo abre pelo `clancy.exe`. No **Nativo**, abre pelo `bin\native\clancy-game.exe`. O motor nativo precisa ser preparado pelo Clancy Launcher na primeira vez e após atualizações: clique em **Jogar** nele uma vez. O launcher avisa quando essa preparação estiver pendente. A versão do Clancy exibida é a do arquivo `VERSION` da instalação.

Em **Configurações**, **Monitor** e **Resolução de render** podem ser escolhidos sem abrir o Clancy Launcher. As escolhas valem para todos os perfis e para os dois motores, só nas sessões abertas por este launcher, por meio de `CLANCY_MONITOR` e `CLANCY_RESOLUTION`. Enquanto uma resolução estiver definida aqui, ela tem prioridade sobre a do Clancy e a do menu do jogo. No motor nativo, um monitor escolhido no menu F1 do jogo prevalece sobre o daqui. **Usar a opção do Clancy** volta a seguir o Clancy Launcher, cujo `launcher.ini` nunca é alterado.

**Desempenho** vale só para o motor nativo e para as sessões abertas por este launcher. **Equilibrado** usa 75% de carros e pedestres, 60% da distância de detalhes e liga o Reverse ReBAR, que guarda texturas na memória do PC antes de a da placa encher. **Máximo FPS** usa 50%, 40% e também desliga o ray tracing, o que escurece interiores. **Extremo** usa 25%, 30% e também desliga o ray tracing: as ruas ficam bem mais vazias e os detalhes aparecem mais perto. Enquanto um modo estiver escolhido, ele tem prioridade sobre essas opções no Clancy e no menu do jogo. A geração de quadros, o upscaler e as texturas continuam como estão no Clancy.

Com um modo de desempenho escolhido, o launcher também define `CLANCY_NATIVE_RENDER_GPU_UPLOAD=1`, a menos que a variável já esteja no Clancy Launcher. Assim o jogo continua gravando direto na memória da placa, mesmo depois de o Clancy anotar uma queda grande de FPS e passar a usar cópias, que custam mais processador. No Clancy 3.1.12, a variável é sempre definida, porque nele o modo por cópias causa o erro `0x887A0005` ao abrir. O 3.1.13 corrige esse erro.

**Dividir a iluminação entre dois núcleos** define `CLANCY_LIGHTING_PARTS=2` no motor nativo, com ou sem um modo de desempenho. A iluminação é a tarefa mais longa que o processador faz em cada quadro. O Clancy deixa essa divisão desligada por padrão, e o ganho ainda não foi medido. Desmarque a opção se o jogo fechar ou a luz piscar.

## Tempo de jogo, Discord e notícias

- O perfil mostra o total de jogo, a duração da última sessão e o horário em que ela terminou. O tempo é contado desde a detecção da janela do jogo hospedada pelo Clancy até a saída do processo. Sessões pela interface e pelo atalho usam o mesmo histórico, armazenado em `%LOCALAPPDATA%\GTA VI Launcher\play-history`.
- Para ativar o **Rich Presence**, marque **Mostrar atividade no Discord** em **Configurações**. Com o Discord desktop aberto, a atividade mostra o nome do jogo, a capa e o tempo desde o início do Clancy, e é removida quando o processo termina. O nome do perfil fica privado. O launcher usa o cadastro [Grand Theft Auto VI do Discord](https://discord.com/games/1445160676522856458). O Discord não documenta o uso desse cadastro por programas de terceiros, então ele pode deixar de funcionar.
- A Hero mostra três notícias em destaque da página oficial de GTA VI, com as capas fornecidas pelos próprios artigos do Newswire. Os últimos cards e suas capas ficam no cache local para uso offline. O botão **Abrir Newswire** abre a lista oficial de GTA VI no navegador.

## Backup no Google Drive

Escolha em **Configurações** uma pasta do **Meu Drive** gerenciada pelo Drive para computador. O modo espelhado permite gravar o backup com o PC offline. No modo streaming, o Drive para computador precisa estar disponível para gravar na unidade virtual.

- Os dois executáveis fazem backup de `saves` e `storage` antes de abrir o jogo e após seu encerramento. Uma sessão sem alterações reutiliza o backup mais recente.
- Perfis novos, ZIPs locais e logs ficam em `%LOCALAPPDATA%\GTA VI Launcher`. Assim, a pasta dos executáveis pode ficar no OneDrive sem sincronizar os saves ativos. O launcher copia o ZIP para `GTA VI Saves\ID-do-perfil` no destino escolhido e confere o SHA-256 da cópia. Se o destino estiver inacessível, **Fazer backup** tenta enviar novamente os arquivos locais.
- A confirmação de gravação na pasta do Drive é local. Para testar o ciclo completo, aguarde o upload, abra [Google Drive](https://drive.google.com/), baixe o mesmo ZIP pelo navegador para Downloads e escolha **Verificar cópia baixada**. Use o nome original do arquivo.
- Se alguém jogou direto pelo Clancy e o progresso novo não aparece no launcher, feche o Clancy, selecione o perfil e clique em **Importar saves**. Escolha a pasta `data` do Clancy (a que contém `7952987A\saves`); a pasta `7952987A` ou `saves` também funciona. O launcher mostra quantos arquivos serão importados, faz um backup dos saves atuais do perfil, copia `saves` e `storage` para uma pasta nova, confere o SHA-256 de cada arquivo e só então ativa a cópia. Os saves anteriores e a pasta de origem permanecem no disco.
- Para recuperar um ZIP, selecione seu perfil e **Restaurar backup**. O launcher valida o perfil, o conteúdo e o SHA-256 de cada arquivo. A restauração só passa a ser usada depois de gravar todos os arquivos em uma pasta nova. Os dados anteriores permanecem na pasta original. Guarde também `config\settings.json` em local privado, pois ele contém os IDs usados para associar os backups.

Os perfis separam o progresso dentro da mesma conta do Windows. Quem tem acesso à conta também tem acesso às pastas e aos backups. Os arquivos do Drive seguem as permissões da pasta escolhida. A V1 mantém o histórico local sem exclusão automática.

## Compilar e testar

Com o SDK do .NET 10.

```powershell
dotnet build
dotnet run --project tests/Launcher.Core.Tests
.\scripts\Publish.ps1
```

O script gera os executáveis portáteis em `dist`. Referências: [Clancy 3.1.1](https://github.com/ka1qux/clancy-larp/blob/v3.1.1/docs/environment-variables.md), [streaming e espelhamento do Drive](https://support.google.com/drive/answer/13401938?hl=pt-BR).
