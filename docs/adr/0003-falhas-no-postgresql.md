# 3. As falhas saem da fila de erro e vão para o PostgreSQL

Aceita em janeiro de 2027.

Uma fila sabe entregar a próxima mensagem e pouco mais. Para agrupar por causa, escolher quais voltam, saber que uma delas já falhou três vezes ou por que outra foi descartada, é preciso poder consultar, e uma fila não permite.

## Decisão

A `admin-api` [lê as filas](../../src/AdminApi/Failures/FailureIntake.cs) `_error` e `_skipped` assim que algo chega, grava, e só então confirma. Em qualquer instante existe uma cópia na fila, na tabela ou nas duas.

A linha é única por fila e id da mensagem, e o número de reenvios viaja num header. A mensagem que falha de novo reabre a mesma linha. Uma cópia antiga, entregue duas vezes porque o processo morreu antes do ack, não muda nada. Sem id, a mensagem é reconhecida pelo hash do corpo, então duas iguais contam como uma.

O corpo fica em `bytea`. O que falhou pode ser justamente o que não dá para ler, e uma mensagem dessas não pode travar as que vêm atrás.

## Alternativas rejeitadas

- **Deixar na fila de erro e mover com um laço**, como na primeira versão. O laço tornava a pegar a mensagem que tinha acabado de falhar outra vez e contava de novo: com 200 mensagens que falham sempre e `count=5000`, respondeu que tinha reenviado 417.
- **Plugin Shovel.** Dá para limitar [quantas mensagens](https://www.rabbitmq.com/docs/shovel-dynamic) ele move, mas não escolher quais, e não fica registro.

## Custo

- Mais um banco que precisa estar no ar. Sem ele, as falhas esperam na fila de erro e o console diz que o PostgreSQL não responde.
- Dados de cliente passam a existir em mais uma tabela, e aqui nada os apaga. Num sistema real, faltaria definir por quanto tempo guardar.
- Quem abre a fila de erro direto no RabbitMQ a encontra vazia.

Testes: [FailureIntakeTests](../../tests/IntegrationTests/FailureIntakeTests.cs), inclusive com corpo vazio, binário e com NUL, que o PostgreSQL não aceita em texto.
