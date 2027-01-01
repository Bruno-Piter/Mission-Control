# 1. Outbox só na order-api

Aceita em janeiro de 2027.

Gravar no banco e publicar no broker são duas operações em dois sistemas. Se o processo morre entre uma e outra, sobra um pedido que ninguém vai cobrar ou um evento de um pedido que não existe.

## Decisão

A `order-api` grava o pedido e o evento [na mesma transação](../../src/OrderApi/OrderEndpoints.cs), e um serviço em segundo plano envia o evento. Ela precisa disso porque ninguém vai refazer o trabalho dela: o cliente recebeu 202 e foi embora.

Os workers não têm outbox. O broker só esquece uma mensagem depois do ack, então uma queda em qualquer linha faz [o método](../../src/BillingWorker/OrderCreatedConsumer.cs) rodar de novo do começo. Para a segunda execução não repetir o efeito, a ordem é esta:

1. ler a cobrança gravada;
2. se não houver, cobrar usando o id do pedido como chave, e gravar com `ON CONFLICT DO NOTHING`;
3. publicar a partir da linha, mesmo que ela já estivesse lá;
4. ack.

O passo 3 é o que faltava na primeira versão. Ela via a cobrança gravada, concluía que era mensagem repetida e parava, sem saber se o evento tinha saído.

## Alternativa rejeitada

Inbox e outbox do MassTransit também nos workers. Seriam três tabelas a mais por serviço, sem resolver a parte difícil: a cobrança acontece em outra empresa, fora de qualquer transação daqui. A chave no provedor continuaria necessária, e com ela a ordem acima já basta.

## Custo

Se um worker morre entre a publicação e o ack, o evento sai de novo. Todo consumidor precisa tolerar evento repetido, e aqui cada um tem uma chave única que reconhece a repetição.

O evento também passa pelo banco antes de ir para a fila, e isso leva tempo. Com tudo num computador só, em duas rodadas de 30 pedidos, metade foi cobrada até 15 ms depois de aceita, e nove em cada dez, até 42 ms. Para medir em outro lugar, no banco `orders`:

```sql
SELECT percentile_cont(0.5) WITHIN GROUP (ORDER BY s.at - o.accepted_at)
FROM orders o JOIN order_steps s ON s.order_id = o.id
WHERE s.kind = 'Charged';
```

Testes: `A_worker_that_dies_after_any_step_charges_once_and_still_publishes`, com o worker parado depois de cobrar, de gravar e de publicar, em [BillingTests](../../tests/IntegrationTests/BillingTests.cs). `An_order_accepted_without_the_broker_is_announced_when_it_comes_back`, em [OrderTests](../../tests/IntegrationTests/OrderTests.cs).
