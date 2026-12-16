# Ritmo Foco

Escolha os sites que mais distraem você e reserve tempo para trabalhar ou estudar no Windows. Se a vontade de abrir um deles aparecer, o Ritmo Foco pede que você digite uma frase inteira antes de liberar o acesso.

**Windows x64 · Português do Brasil · Pré-lançamento 0.2.1-beta.4**

[Baixar a versão beta](https://github.com/LucasPavani19/ritmo-foco/releases/tag/v0.2.1-beta.4) · [Instalação](#instalação) · [Permissões](#por-que-o-windows-pede-permissão) · [Política de privacidade](Privacidade.txt)

![Preparação da sessão com o perfil Estudo e três sites selecionados](docs/images/preparar.png)

## Antes de começar

O bloqueio vale para **todas as contas do computador** e continua com a janela fechada. Para liberar os sites antes do prazo pelo aplicativo, você precisa digitar **549 caracteres à mão, sem colar**. A opção **Continuar focando** devolve você à sessão.

| Como você quer focar? | O que escolher |
| --- | --- |
| Uma sessão com hora para acabar | Defina a duração em minutos e clique em **Iniciar foco avulso**. |
| Alternar foco e descanso | Selecione **Pomodoro** e clique em **Configurar Pomodoro**. O padrão é de quatro blocos de 25 minutos com pausas de 5. |
| Decidir depois quando terminar | Selecione **Sem prazo** e clique em **Iniciar sem prazo**. O bloqueio permanece após reiniciar o PC e só termina pelo app com a frase completa. |
| Apenas ouvir ou mixar sons | Abra **Sons** no menu lateral, escolha uma combinação pronta ou ajuste cada faixa e o volume geral, ative ou desative o aviso sonoro de conclusão, feche a janela e controle a reprodução pela tela principal ou durante qualquer sessão. |

## Instalação

1. Baixe **RitmoFoco-0.2.1-beta.4-Setup.exe** e **SHA256SUMS.txt** nos [arquivos do pré-lançamento](https://github.com/LucasPavani19/ritmo-foco/releases/tag/v0.2.1-beta.4).
2. Esta beta ainda está **sem assinatura digital**. Confira a origem e compare o código SHA-256 do instalador com a linha correspondente no arquivo de verificação. Se houver divergência ou alerta de ameaça, interrompa a instalação.
3. Feche o Ritmo Foco se estiver atualizando. Execute o instalador, confira a solicitação de administrador e leia a política de privacidade. Deixe **Iniciar Ritmo Foco** marcado para abrir o programa ao concluir.
4. Escolha um perfil ou clique em **Editar lista** e digite um domínio por linha, como `youtube.com`. Use **Testar bloqueio** para aplicar e remover temporariamente as regras de um domínio. O teste confere o arquivo local sem abrir o site.

<details>
<summary>Como calcular o SHA-256 no PowerShell</summary>

Abra o PowerShell na pasta do download e execute o comando abaixo.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\RitmoFoco-0.2.1-beta.4-Setup.exe
```

O valor de **Hash** deve coincidir com o publicado. Essa conferência verifica a integridade do download. A assinatura digital do editor ainda está pendente.

</details>

**Atualização da versão 2.1.8.** Execute o novo instalador por cima da versão instalada. Os perfis são mantidos. A versão do produto é `0.2.1-beta.4` e a versão interna do arquivo é `2.1.12.0`, mantendo a sequência das compilações anteriores.

## Durante o foco

Adicione outros sites pelo botão **Adicionar sites**. Os que já estão bloqueados permanecem até o fim da sessão. Você pode estender um foco com prazo em 5, 10 ou 15 minutos. O cronômetro flutuante pode ser ocultado, e minimizar a janela recolhe o aplicativo para a bandeja do sistema com acesso rápido a pausar/retomar som, abrir o mixer e mostrar o cronômetro. Acompanhe seu ritmo diário e sequência em **Estatísticas**.

![Sessão retomada com prazo, domínios bloqueados e opções de extensão](docs/images/foco.png)

<details>
<summary>Como funciona a liberação antecipada</summary>

Clique em **Encerrar foco antes do fim**. A janela abre sobre o aplicativo, com o campo de digitação selecionado. Ao completar a frase, confirme em **Encerrar sessão**. Se o prazo vencer enquanto você digita, a janela fecha e a liberação segue automaticamente.

![Confirmação de encerramento com progresso da digitação](docs/images/frase.png)

</details>

## Pomodoro e sons

Ao terminar um bloco, o som pausa e você decide se deseja descansar e continuar ouvindo. Durante a pausa os sites ficam liberados. Clique em **Iniciar próximo bloco** quando estiver pronto. Minimize o app para manter o ciclo. Fechar o aplicativo interrompe a sequência de blocos, mas preserva o bloqueio atual até o prazo.

| Configurar um ciclo | Ouvir sem iniciar uma sessão |
| --- | --- |
| ![Pomodoro com foco, pausa, blocos, som e volume](docs/images/pomodoro.png) | ![Player de sons com chuva leve selecionada](docs/images/sons.png) |

Chuva leve, ondas, pássaros, lareira e piano funcionam offline e podem ser combinados livremente no **Mixer de sons** (com combinações prontas, volume geral, aviso sonoro opcional ao fim de blocos/sessões, vínculo por perfil e troca ao vivo mesmo com a sessão ou o Pomodoro em andamento). Consulte as [fontes e licenças CC0 das gravações](Audio/LICENCAS.txt).

## Por que o Windows pede permissão?

| Momento | O que acontece |
| --- | --- |
| Instalação ou atualização | O assistente copia os arquivos para Arquivos de Programas, cria o atalho, registra o desinstalador e configura a recuperação. |
| Primeiro bloqueio, teste ou liberação | O Windows pode pedir autorização para abrir o auxiliar administrativo. Ele usa o PowerShell para alterar o arquivo `hosts`, atualizar o cache DNS e agendar a liberação. O auxiliar termina quando você fecha o aplicativo. |
| Recuperação | O Agendador de Tarefas executa a liberação no prazo. Outra tarefa, `RitmoFoco-Recuperacao`, roda como SYSTEM na inicialização e a cada cinco minutos para verificar sessões vencidas. |
| Desinstalação | O assistente remove as regras de bloqueio, as tarefas e os arquivos do programa. |

O aplicativo usa a resolução de nomes do Windows. Uma conexão aberta, conteúdo em cache ou um proxy com resolução própria pode continuar dando acesso. Adicione subdomínios específicos quando necessário. O Ritmo Foco inclui a variante com `www` e alguns endereços adicionais do YouTube.

## Privacidade e remoção

O aplicativo funciona sem cadastro ou telemetria. Perfis, histórico local de estatísticas e preferências ficam em `%LOCALAPPDATA%\RitmoFoco`. Durante o bloqueio, outros usuários com acesso de leitura ao arquivo `hosts` podem ver os domínios. Consulte a [política de privacidade](Privacidade.txt), também disponível no instalador e em **Privacidade e sons**.

Para apagar seus dados locais, encerre o foco e o ciclo e escolha **Privacidade e sons → Apagar meus dados**. Para remover o programa, feche a janela e abra **Configurações → Aplicativos → Aplicativos instalados → Ritmo Foco → Desinstalar**. A desinstalação libera os sites de todas as contas e mantém as preferências individuais para reinstalação.

## Desenvolvimento e testes

O projeto usa C# com Windows Forms e .NET Framework. Consulte o [guia de compilação e testes](docs/DESENVOLVIMENTO.md). Ao relatar um problema, informe a versão do Windows, o modo de foco e os passos para reproduzir. Oculte os domínios e dados pessoais das capturas.

## Licença

O código do Ritmo Foco usa a [licença MIT](LICENSE). As gravações têm [licenças próprias](Audio/LICENCAS.txt).
