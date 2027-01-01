# Estado da v1.5.3

- O modo **Desempenho** alivia o processador e a memória da placa no motor nativo. Ele também mantém a gravação direta na memória da placa.
- O modo **Extremo** e a opção experimental de dividir a iluminação entre dois núcleos reduzem mais o trabalho do processador por quadro. O efeito dos dois ainda não foi medido no jogo.
- O código do Clancy 3.1.19 mantém o formato da prévia, a preparação do motor nativo e os valores usados pelos modos de desempenho. Uma sessão com o 3.1.19 ainda não foi testada. O 3.1.12 recebe o contorno do erro `0x887A0005` ao abrir. Quando o jogo não abre, a mensagem mostra o motivo gravado no log.
- A prévia dos motores Nativo e Normal do Clancy 3 é reconhecida, e o jogo abre no motor escolhido no Clancy Launcher. O formato das versões anteriores, sem escolha de motor, continua aceito.
- No motor nativo, o launcher confere a preparação antes de abrir, acompanha o jogo quando ele se reabre pelo menu F1 e bloqueia backups e restaurações enquanto `clancy-game.exe` estiver aberto.
- Monitor e resolução de render podem ser definidos nas configurações e têm prioridade sobre as opções do Clancy, sem alterar o `launcher.ini`.
- A versão exibida do Clancy vem da instalação. A prévia é atualizada quando a versão ou as opções do Clancy mudam.
- As configurações pedem só a pasta raiz do Clancy e localizam o runtime, os saves e o cache. Instalações incompletas recebem um aviso antes de jogar.
- A janela maximizada respeita a área útil da tela. A barra de status permanece visível durante a rolagem e o resumo do perfil fica no canto inferior direito.
- A tela principal aceita uma logo vertical maior e alterna os PNGs numerados de `assets/backgrounds` com transição suave. O pacote de distribuição traz as pastas de imagens vazias.
- O botão Jogar tem fundo em gradiente, contorno e texto preto. O painel de notícias fica acima das ações de perfil, no canto inferior esquerdo, e mantém as capas e os títulos em cache.
- O seletor de fotos na criação do perfil mostra as imagens de `assets/profiles` em três colunas, com 76 × 76. O launcher usa `pfp-1.png` por padrão e exibe a foto no seletor de perfis.
- Um arquivo local em `assets/icons/launcher.ico` personaliza a janela e os atalhos de perfil.
- A interface e os atalhos registram tempo de jogo por perfil. A contagem começa quando a janela do título hospedada pelo Clancy é detectada e termina com a saída do processo.
- O Rich Presence é opcional e comunica com o Discord desktop usando o cadastro e a capa fixos do jogo.
- **Importar saves** copia para o perfil os saves de outra pasta do Clancy, com backup prévio e verificação SHA-256.

## Base da v1.1

- O seletor de perfil fica no cabeçalho e começa sem seleção.
- Cada sessão consulta a prévia do Clancy. Os parâmetros de exibição e renderização e o perfil de console seguem a prévia. O caminho de dados continua sob controle do perfil de jogador. Configurações adicionais dos arquivos do Clancy são importadas para os perfis gerenciados. Os arquivos do perfil original são lidos sem edição pelo launcher.

- Seleção explícita de perfil a cada abertura, configuração local, atalhos individuais e executável direto com o mesmo serviço de execução.
- Snapshots por perfil com arquivos do Clancy limitados a saves e storage. A primeira validação de um backup verifica cada arquivo pelo SHA-256.
- Backups locais e perfis novos em LocalAppData, fora da pasta dos binários que pode ficar em OneDrive. Cópia para a pasta do Google Drive e comparação SHA-256.
- O teste com saves sintéticos gravou o ZIP em Meu Drive pelo cliente de desktop e restaurou o conteúdo a partir da unidade do Drive. O SHA-256 retornado pelo servidor do Google coincidiu com o calculado localmente.
- Restauração verificada em nova pasta. A configuração atômica muda o destino somente após a conclusão. Os dados anteriores permanecem no disco.
- Personalização por imagem e logo externos. Sem integração de telemetria.
- No perfil original, opções exclusivas dos arquivos de configuração, como VSync, dependem de estarem gravadas em disco pelo Clancy.
- A janela WPF do executável publicado abriu no Windows. O teste de integração executou um processo simulado, validou o diretório do perfil e capturou o log.
- Os testes de integração usaram dados sintéticos.
