# SaudeDisco

Programa para Windows que mostra a saúde dos discos (SMART / NVMe) e o espaço livre, lendo direto do
hardware, sem instalar nada e sem biblioteca de terceiros. Um único `.exe`, em C#.

- Lê HD, SSD SATA, NVMe, USB (SAT) e discos atrás do Intel RST.
- Leitura automática de hora em hora, uma vez ao dia ou uma vez na semana.
- Gráficos de espaço, temperatura, setores com problema e vida útil do SSD.
- Estima em quantos dias o disco enche.
- Grava arquivos TXT de largura fixa para outros sistemas lerem.
- **Só lê**: não envia ao disco nenhum comando de gravação ou de alteração.

![Aba Configuração](imagens/configuracao.png)
![Aba Estatísticas, com dados fictícios](imagens/estatisticas.png)

## Como começar
Requisitos: Windows com .NET Framework 4 (já vem no Windows 10 e no 11) e permissão de administrador.

1. Rodar o `compilar.cmd`. Ele usa o compilador que já vem no Windows e gera o `SaudeDisco.exe`.
2. Abrir o `SaudeDisco.exe`, escolher a pasta, marcar o que fazer e clicar em Executar.

## Janela de configuração (suporte)
Abrir o `SaudeDisco.exe` (duplo clique) e aceitar o pedido de administrador.

1. **Situação**: mostra se a leitura automática está configurada, a última e a próxima execução, e
   se o computador é físico ou máquina virtual.
2. **Pasta para salvar as informações**: onde os outros sistemas vão ler. "Procurar" completa com a
   subpasta `SaudeDisco`. Letra de rede é trocada pelo caminho `\\servidor\...`.
3. **O que fazer**: marcar uma ou mais caixas e clicar em Executar:
   leitura automática de hora em hora (recomendado), uma vez ao dia ou uma vez na semana (só uma delas; também
   serve para atualizar); remover; ler agora; demonstrações; abrir o relatório.

- Pasta em outro computador: aparece o campo da senha do Windows (a senha, não o PIN). Ela vai direto
  para o Agendador do Windows; o programa não a grava.
- Aviso "OUTRA VERSÃO": o .exe aberto é diferente do que está agendado. Marcar uma das opções Configurar e executar.
- A demonstração pergunta onde salvar. **Não**: em `%TEMP%\SaudeDisco-demonstracao`. **Sim**: na pasta
  configurada, para testar a integração; os dados fictícios substituem os arquivos reais até a próxima
  leitura e podem gerar avisos nos outros sistemas. Eles não entram no histórico nem nas estatísticas.

## Estatísticas
Aba com gráficos feitos a partir da pasta `historico`:
- **Unidade**: espaço usado x tamanho e variação do uso por dia; aumento por dia e dias até 1 GB livre;
- **Disco**: temperatura, setores com problema (ou erros de mídia, no NVMe) e vida útil do SSD.

O período conta da última leitura; acima de 7 dias sai um ponto por dia. O valor aparece ao passar o
mouse. "Abrir planilha" abre uma cópia do CSV em `%TEMP%` (o original não pode ficar travado).
"Mostrar um exemplo" usa dados fictícios, só na tela.

## Linha de comando
    SaudeDisco.exe /ler [/silencioso] [/saida PASTA] [/simular]

- sem nenhuma opção: abre a janela (chamado sem ninguém na tela, só lê, como `/silencioso`);
- `/ler`: lê os discos e abre o relatório no navegador;
- `/silencioso`: não abre o navegador (Agendador de Tarefas ou chamada por outro sistema);
- `/saida PASTA`: onde gravar. Padrão: subpasta `SaudeDisco` ao lado do .exe; se o .exe já
  estiver dentro de uma pasta `SaudeDisco`, grava nela mesma;
- `/simular`: discos fictícios, para ver a tela. Use com `/saida` em outra pasta.

## Leitura automática pela linha de comando (o mesmo que a janela faz)
    SaudeDisco.exe /agendar [/cada hora|dia|semana] [/saida PASTA]
    SaudeDisco.exe /desagendar

- Copia o .exe para `C:\Program Files\SaudeDisco` e cria a tarefa `SaudeDisco` do Windows (hora: aos 5
  minutos; dia: 03:05; semana: segunda-feira, 03:05; desligado no horário, roda ao ligar). A cópia
  existe porque a tarefa roda com poder total: na pasta das informações, onde os usuários gravam, qualquer um poderia trocar o programa.
- Sem `/saida`, grava na pasta padrão, contada a partir de onde o .exe foi executado.
- Pasta neste computador: conta SYSTEM, sem senha. Pasta em outro computador (só `\\servidor\...`,
  letra de rede não serve): usa o usuário atual e pede a senha do Windows dele.
- No fim roda a tarefa uma vez e confere se o arquivo foi gravado.
- Para atualizar o programa: rodar `/agendar` de novo com o .exe novo.
- `/desagendar` remove a tarefa e a cópia; as leituras gravadas ficam.

## Espaço em disco
O relatório mostra tamanho, usado e livre de cada unidade com letra (GB de 1024, como o
Explorador; barra vermelha com menos de 10% livre).
- **Crítico**: unidade fixa, de 10 GB ou mais, com até 1 GB livre. Código de saída 2.
- **Uso por dia**: média do aumento nos últimos 30 dias, uma leitura por dia (a última),
  a partir de 7 dias de histórico. Uma limpeza grande e única sai da conta.
- **Dias restantes**: até sobrar 1 GB livre, nesse ritmo.
- Histórico em `historico\espaco_<computador>_<letra>.csv`.
- Gravando na pasta de outro computador, o espaço não vai para o TXT.

`espaco-disco.txt` (largura fixa; tamanhos em MB; tudo com 9 = não informado):

| Registro | Campos |
|---|---|
| H | tipo x(1), data 9(8), hora 9(6), computador x(30), unidades 9(3) |
| U | tipo x(1), situação x(1) (O normal, R crítico, N não informado), disco 9(2), letra x(2), nome x(30), total 9(9), usado 9(9), livre 9(9), uso por dia 9(9), dias restantes 9(5), dias de histórico 9(3), mensagem x(200) |

Com leitura semanal, a estimativa de dias leva cerca de 3 semanas para aparecer.

Fontes: `SaudeDisco.cs` (leitura, tarefa, relatório), `Janela.cs` (janela) e
`Estatisticas.cs` (gráficos). C# 5, .NET Framework 4, sem biblioteca de terceiros.
Compilar: `compilar.cmd` (usa o csc.exe do próprio Windows).

Arquivos gerados: `saude-disco.html`, `saude-disco.txt` e `historico\<modelo>_<série>.csv`
(uma linha por execução). Em caso de erro: `saude-disco-erro.txt`.

Código de saída: 0 bom, 1 atenção, 2 ruim, 3 algum disco não lido, 4 só disco virtual, 9 erro.

## Situação do disco
- **Ruim**: o disco atingiu o próprio limite de falha; alerta crítico do NVMe; ou, em HD,
  setores realocados/pendentes/incorrigíveis ou erros não corrigidos AUMENTARAM em relação
  à leitura mais antiga dos últimos 30 dias (no NVMe, erros de mídia).
- **Atenção**: em HD, qualquer desses contadores acima de zero; em SSD SATA, só se aumentarem;
  vida útil do SSD até 10%; temperatura (HD 55 °C, SSD 70 °C); erros de comunicação aumentando.
- **Não lido**: nenhum caminho funcionou. Nunca é mostrado como bom.
- **Virtual**: disco de máquina virtual (Hyper-V, VMware, VirtualBox, QEMU, Xen, nuvem) ou VHD
  montado. Não é lido (alguns respondem um SMART falso, sempre bom).

## Servidor virtualizado
Rodar o .exe no servidor FÍSICO, como administrador, gravando pela rede na pasta da máquina virtual:
`SaudeDisco.exe /silencioso /saida "\\MAQUINA-VIRTUAL\COMPARTILHAMENTO\SaudeDisco"`.
Dentro da máquina virtual, se só houver disco virtual, o programa grava apenas o
`saude-disco-virtual.html` com essa orientação: não grava o `saude-disco.txt`,
mas grava o `espaco-disco.txt`, que é o espaço da própria máquina virtual. Por isso, em servidor
virtualizado o programa roda nos dois: no físico (saúde) e na máquina virtual (espaço).
Também apaga o `saude-disco.txt` que a própria máquina virtual gravou antes e mantém o do servidor físico.
Para ver essa tela: `/simular-virtual`.

## Caminhos de leitura
NVMe; ATA direto; SMART do Windows; USB (SAT 16 e SAT 12); RAID pelo driver (CSMI, Intel RST);
RAID de servidor com chip MegaRAID (Dell PERC e similares).
O relatório mostra em "Como foi lido" cada tentativa e o código de erro.
No MegaRAID/PERC cada disco físico sai com o número da baia, junto com os erros de mídia e o aviso de falha
da controladora; o volume mostra o estado do RAID (degradado = Ruim). Disco SAS: só os dados da
controladora, sem atributos SMART. Cada pedido tem limite de 10 segundos na controladora e de 15 no
programa; sem resposta, nenhum outro é enviado e o relatório sai assim mesmo. Conferido em uma
PERC H355 com SSD SATA. Com um disco físico só, o relatório avisa que não há espelhamento.
Fora do alcance: HP Smart Array, NVMe em adaptador USB e
NVMe atrás do Intel RST quando o driver não repassa a consulta.

## Integração
Outros sistemas leem o `saude-disco.txt` e o `espaco-disco.txt` na pasta configurada. Conferir a data do
registro `H` antes de avisar alguém: leitura antiga pode ser tarefa parada.

## Layout do saude-disco.txt (largura fixa, ASCII sem acentos, CRLF)
Numérico todo com 9 = não informado.

Registro `H` (48): tipo x(1), data/hora 9(14) aaaammddhhmmss, computador x(30), discos 9(3).

Registro `D` (358), um por disco:

| Pos | Campo | PIC |
|---|---|---|
| 1 | tipo "D" | x(1) |
| 2 | situação: O bom, A atenção, R ruim, N não lido, V virtual (ignorar) | x(1) |
| 3 | número do disco (99 = dentro do RAID) | 9(2) |
| 5 | modelo | x(40) |
| 45 | série | x(30) |
| 75 | letras (ex. "C: D:") | x(20) |
| 95 | tipo: HD, SSD, NVME | x(4) |
| 99 | tamanho em GB | 9(7) |
| 106 | temperatura | 9(3) |
| 109 | horas ligado | 9(7) |
| 116 | vida útil restante do SSD, % | 9(3) |
| 119 | setores realocados | 9(10) |
| 129 | setores pendentes | 9(10) |
| 139 | setores incorrigíveis | 9(10) |
| 149 | erros de mídia (NVMe) | 9(10) |
| 159 | mensagem | x(200) |

## Aviso
Um disco pode falhar sem dar sinal nenhum. Este programa não substitui o backup.

## Créditos
A vida útil dos SSD WD e SanDisk é interpretada com a mesma regra do
[CrystalDiskInfo](https://github.com/hiyohiyo/CrystalDiskInfo), de onde vem também o protocolo do MegaRAID/PERC. Este projeto não tem ligação com ele.

## Licença
[MIT](LICENSE)
