# 2. Esperar na fila em vez de desligar o consumo

Aceita em janeiro de 2027.

Quando o provedor de pagamento cai, toda cobrança falha. Sem cuidado, mil pedidos viram mil falhas na tela de alguém, por um problema que passa sozinho.

## Decisão

É o tipo do erro que diz se vale a pena esperar. Provedor ou banco fora do ar: a mensagem tenta de novo [a cada 10 s, até 120 vezes](../../src/ServiceDefaults/RetryOptions.cs), o que dá 20 min mais o tempo de cada tentativa. Cada worker segura 4 por vez, e as outras esperam na fila. Com qualquer outro erro, a mensagem falha na primeira tentativa e aparece no console em segundos.

Assim, com um worker, uma hora de provedor fora deixa no máximo 12 mensagens para alguém reenviar, com dez pedidos na fila ou com dez mil.

## Alternativas rejeitadas

- **Kill switch do MassTransit**, que desliga o consumo quando a taxa de erro sobe. Ele só fica sabendo da falha [depois que as tentativas acabaram](https://github.com/MassTransit/MassTransit/blob/v8.5.13/src/MassTransit/Transports/Components/KillSwitch/KillSwitch.cs), quando a mensagem já está indo para a fila de erro. Até ele agir, as falhas já estão na tela.
- **Circuit breaker no consumo.** Enquanto está aberto, cada mensagem falha na hora, e a fila inteira escorre para a fila de erro.
- **Segurar a próxima tentativa no broker.** O plugin que o MassTransit 8 usa para isso foi [arquivado](https://github.com/rabbitmq/rabbitmq-delayed-message-exchange) pela equipe do RabbitMQ e hoje depende de um [fork da CloudAMQP](https://github.com/cloudamqp/rabbitmq-delayed-message-exchange). Desde o RabbitMQ 4.3, uma [fila quorum](https://www.rabbitmq.com/docs/quorum-queues) sabe segurar sozinha a mensagem devolvida, mas as filas aqui são clássicas, num broker de um nó só.

## Custo

- Numa queda longa, 4 mensagens por worker esgotam as tentativas a cada 20 min. A espera termina com elas e recomeça com as 4 seguintes, então o histórico pode mostrar a mesma queda em mais de uma linha.
- Num dia normal, cada worker também só atende 4 cobranças por vez. Para ir mais rápido, é preciso subir outro.
- Se as filas passarem a ser quorum, a espera toda precisa ficar abaixo de 30 min, que é quando o RabbitMQ [toma de volta](https://www.rabbitmq.com/docs/consumers) uma mensagem sem ack.

Testes: `An_outage_at_the_provider_ends_without_a_single_failure`, `A_database_outage_waits_like_any_other` e `Stopping_a_worker_that_is_waiting_gives_the_message_back`, em [BillingTests](../../tests/IntegrationTests/BillingTests.cs).
