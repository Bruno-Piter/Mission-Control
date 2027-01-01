# Mission Control

[English](README.en.md)

Doze cobranças falharam de madrugada. Quem está de plantão precisa saber se os clientes já pagaram e se dá para mandar de novo sem cobrar ninguém duas vezes.

Mission Control é o console que essa pessoa abre. Ele mostra o que parou, desde quando e o que fazer, e devolve às filas o que falhou, sem perder mensagem nem cobrar em dobro. Os testes param o worker entre duas linhas de código, cortam a conexão com o broker e com o banco de dados e, no fim, conferem o extrato do provedor de pagamento.

C# e .NET 10, RabbitMQ 4.4, MassTransit 8, PostgreSQL 18, OpenTelemetry, React 19, TypeScript e Docker. Transactional outbox, consumidores idempotentes, publisher confirms, DLQ com reenvio e trace distribuído.

![O console com doze cobranças em falha, agrupadas numa linha só, e o botão para reenviar uma como teste](docs/console.png)

Por baixo do console há um fluxo completo de pedido, cobrança e aviso ao cliente: quatro serviços que conversam por RabbitMQ, cada um com o seu banco, e um provedor de pagamento simulado que dá para quebrar de três jeitos. O projeto segue uma regra:

> Se o erro passa sozinho, a mensagem espera na fila. Se não passa, aparece no console na hora, para alguém resolver.

Projeto pessoal de [Bruno Piter](https://github.com/Bruno-Piter). O console é em português; código, API e commits, em inglês.

## Rodar

```
docker compose up --build --wait
```

Precisa do Docker (Engine 25 ou mais novo) e das portas 8080, 5080, 8081, 5672, 15672, 5432, 16686 e 4317 livres.

- Console: http://localhost:8080
- Traces no Jaeger: http://localhost:16686
- RabbitMQ: http://localhost:15672, com `mission` / `mission`
- API de pedidos: http://localhost:8081/orders/summary, com os totais em JSON

Para enviar um pedido sem passar pelo console:

```sh
curl -i -X PUT http://localhost:8081/orders/7d0f1c52-3f0e-4a53-9d0a-2f6b8a3c1e77 \
  -H 'content-type: application/json' \
  -d '{"customerId":"ana","amount":120,"paymentMethod":"card"}'
```

Quem envia escolhe o id. Repetir a chamada não cria outro pedido nem outra cobrança, e mudar o valor com o mesmo id responde 409. Para acompanhar o pedido, cole o id no campo "Pedido", no alto do console.

## Um incidente em um minuto

![O incidente inteiro: as falhas aparecem, um teste falha de novo, o provedor é corrigido, o resto é reenviado e um pedido mostra cada passo](docs/incidente.gif)

1. "Provedor mudou a resposta", no rodapé, envia 12 pedidos e faz o provedor responder num formato que a cobrança não conhece. As doze falhas têm a mesma causa, então o console agrupa todas numa linha só.
2. "Reenviar 1 para testar", antes de corrigir qualquer coisa. A mensagem volta a falhar, e o grupo continua com 12.
3. "Provedor normal" e outro teste, que agora passa.
4. As outras 11 mensagens vão num reenvio só. A conta fecha: dos 12 pedidos, 11 foram cobrados e 1 teve o cartão recusado. O extrato do provedor mostra que ninguém pagou duas vezes, embora ele já tivesse cobrado na primeira tentativa, antes de responder errado.
5. Abra um dos pedidos. A tela mostra cada passo com a hora e leva ao trace, que é um só do começo ao fim, com a tentativa que falhou e a que deu certo.

Depois, derrube alguma coisa: aperte "Cobrou, mas a resposta se perdeu" e, nos segundos seguintes, rode `docker compose kill billing-worker`. O console mostra o comando que traz o serviço de volta. Quando ele volta, os pedidos terminam, e o extrato continua sem cobrança em dobro.

## O caminho de uma mensagem

```mermaid
flowchart TB
    console["admin-api<br/>grava antes<br/>do ack"] -. reenvio .-> f1@{ shape: das, label: "cobrança" }
    pedidos["order-api<br/>pedido e evento<br/>numa transação"] --> f1
    f1 --> cobranca["billing-worker<br/>id do pedido<br/>é a chave"]
    cobranca -.-> erro@{ shape: das, label: "erro" }
    cobranca --> f2@{ shape: das, label: "aviso" }
    cobranca <--> provedor(["provedor de<br/>pagamento"])
    f2 --> aviso["notifier-worker<br/>um aviso<br/>por pedido"]
    erro -.-> console
```

Os cilindros são filas do RabbitMQ, e a linha pontilhada é o caminho de uma falha que não passa sozinha. O reenvio volta para a fila em que a mensagem falhou. Pela exchange, todos os serviços que assinam o evento a receberiam de novo.

## O que é garantido, e o teste que mostra

| Promessa | Teste |
|---|---|
| Se o broker está fora do ar quando o pedido é aceito, o evento sai assim que o broker volta, mesmo que a API reinicie antes disso | [An order accepted without the broker is announced when it comes back](tests/IntegrationTests/OrderTests.cs#L19) |
| O evento de um pedido aceito espera até existir uma fila que o receba | [An event that no queue receives waits until there is one](tests/IntegrationTests/OrderTests.cs#L48) |
| O worker pode morrer depois de qualquer passo, e o pedido é cobrado uma vez só | [A worker that dies after any step charges once and still publishes](tests/IntegrationTests/BillingTests.cs#L39) |
| Uma resposta que se perdeu é pedida de novo com a mesma chave, e o pedido é cobrado uma vez. Contra um provedor que ignora as chaves, o mesmo teste conta uma cobrança em dobro | [A lost answer is asked again and only the key prevents a double charge](tests/IntegrationTests/BillingTests.cs#L61) |
| Uma queda do provedor mais curta que a espera não gera nenhuma falha. A espera é de [20 minutos](src/ServiceDefaults/RetryOptions.cs#L24); no teste, de 1 minuto | [An outage at the provider ends without a single failure](tests/IntegrationTests/BillingTests.cs#L123) |
| Mensagem ilegível chega ao console e não trava as de trás | [A message nobody can read is kept like any other and blocks nothing](tests/IntegrationTests/FailureIntakeTests.cs#L44) |
| O reenvio só chega ao serviço em que a mensagem falhou | [Resending reaches only the service that failed](tests/IntegrationTests/ResendTests.cs#L121) |
| Um reenvio interrompido por um reinício continua de onde parou, sem cobrança em dobro | [A resend cut in half by a restart goes on and nobody pays twice](tests/IntegrationTests/GroupResendTests.cs#L72) |
| Dez pessoas reenviam o mesmo grupo ao mesmo tempo, e ele sai uma vez só | [Ten people resending the same group send it once](tests/IntegrationTests/GroupResendTests.cs#L142) |
| Um cliente que foi cobrado e nunca foi avisado aparece no console | [A customer who was charged and never told is noticed](tests/IntegrationTests/StatusTests.cs#L85) |
| O que o console não conseguiu ver aparece como traço, nunca como zero | [Without the broker the queues are unknown and the events are counted](tests/IntegrationTests/StatusTests.cs#L130), e [na tela](front/test/App.test.tsx#L72) |

## Como foi testado

São 111 testes de unidade, 75 de integração e 133 da tela. Os de integração usam RabbitMQ e PostgreSQL de verdade e levam de um a quatro minutos, conforme a máquina. Um [proxy TCP](tests/IntegrationTests/Support/Wire.cs) corta a conexão no meio do teste para simular a queda, e o worker que morre é um worker [parado para sempre entre duas linhas do código](tests/IntegrationTests/Support/Freeze.cs). No navegador, o [Playwright](front/e2e) percorre o incidente acima e, em outros testes, derruba a admin-api, o worker e o broker. Essas telas também passam pelo axe, que procura falhas de acessibilidade.

Os próprios testes foram conferidos por mutação: cada proteção do código (o `ON CONFLICT`, o `mandatory`, a espera pela confirmação do broker) foi tirada, uma de cada vez, e os testes que deviam notar a falta rodaram de novo. Pelo menos um precisava falhar. Foram mais de duzentas proteções. Na primeira rodada, seis podiam sair dos serviços e vinte e uma da tela sem que nenhum desses testes notasse. Os testes que faltavam estão [neste commit](https://github.com/Bruno-Piter/Mission-Control/commit/4a5c4c1) e [neste outro](https://github.com/Bruno-Piter/Mission-Control/commit/dd7fb95).

## O que a primeira versão fazia de errado

Esta é a segunda versão. A primeira está na tag [v1.0.0-original](https://github.com/Bruno-Piter/Mission-Control/tree/v1.0.0-original) e, antes de qualquer mudança, rodou contra um broker de verdade para os defeitos aparecerem:

- [Gravava a cobrança e depois publicava o evento](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/BillingWorker/Program.cs#L86-L111). Se algo falhava entre os dois, a mensagem voltava, o worker via a cobrança gravada, registrava que era duplicada e parava. O cliente nunca era avisado, e reenviar da fila de erro dava no mesmo.
- [Respondia 202](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/OrderApi/Program.cs#L72-L73) para um pedido que nenhuma fila tinha recebido.
- Ao reenviar para uma fila que não existia mais, [apagava a mensagem](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/AdminApi/Program.cs#L107-L109) e respondia `"replayed": 1`.
- Devolvia as mensagens [sem persistência](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/AdminApi/Program.cs#L97-L105), e um reinício do broker as apagava.
- Com 200 mensagens que falham sempre e `count=5000`, respondeu que tinha reenviado 417: [tornava a pegar](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/AdminApi/Program.cs#L91-L110) as que tinham acabado de falhar.

## O que aprendi

- O broker confirma uma mensagem que nenhuma fila recebeu, e a descarta. Sem `mandatory`, ninguém fica sabendo.
- Ligar `mandatory` abriu outro buraco. O MassTransit anuncia cada erro com um evento `Fault<T>` que ninguém assina aqui. O broker passou a devolver o anúncio, e a mensagem com erro [não chegava mais à fila de erro](src/ServiceDefaults/Messaging.cs#L62-L64).
- Capturar a exceção não bastava. No MassTransit, quando falha algo publicado pelo contexto da mensagem, a mensagem falha junto, mesmo com a exceção capturada. Uma que já tinha sido processada ia para a fila de erro só porque o aviso ao console não tinha saído. Agora ele sai [pelo barramento](src/ServiceDefaults/ResentFilter.cs#L23-L26).
- Depois de um timeout ninguém sabe se a cobrança foi feita. Perguntar de novo com a mesma chave é o jeito de descobrir.
- Uma mensagem reenviada pode falhar de novo antes de o reenvio estar gravado. A falha nova [espera essa gravação terminar](tests/IntegrationTests/ResendTests.cs#L71) em vez de se perder.
- Para o broker, um worker morto, um que está subindo e um que está reconectando são a mesma coisa: uma fila sem consumidor. O console [pergunta ao próprio worker](src/AdminApi/Situation/Neighbours.cs#L62-L66).
- Um banco que aceita a conexão e nunca responde dá mais trabalho que um banco fora do ar. Cancelar a consulta abre outra conexão, que também espera. O console [desiste de esperar](src/AdminApi/Situation/Sampler.cs#L89-L94) e continua olhando o resto.
- As contagens do painel do RabbitMQ chegam com até cinco segundos de atraso. Pedidas [sem as estatísticas](src/AdminApi/Broker/ManagementApi.cs#L44-L48), vêm da própria fila.

## Decisões

Cada uma traz as alternativas rejeitadas e o custo:

1. [Outbox só na order-api](docs/adr/0001-outbox-so-na-order-api.md)
2. [Esperar na fila em vez de desligar o consumo](docs/adr/0002-esperar-na-fila.md)
3. [As falhas saem da fila de erro e vão para o PostgreSQL](docs/adr/0003-falhas-no-postgresql.md)
4. [O que "reenviar" garante, e até quando](docs/adr/0004-o-que-reenviar-garante.md)
5. [Ficar no MassTransit 8](docs/adr/0005-ficar-no-masstransit-8.md)

## Limites

- O console não avisa ninguém fora da página. Alguém precisa estar com ele aberto.
- Não há login, por isso todas as portas só respondem na própria máquina.
- O broker é um nó só, e não há ordem garantida entre mensagens.
- A chave que impede a cobrança em dobro expira: a Stripe, por exemplo, apaga as dela a partir de 24 horas. Depois disso, se o provedor cobrou e o worker não ficou sabendo, reenviar cobra de novo. O console avisa quando a falha tem mais de um dia, e a decisão 4 explica o caso.
- O provedor simulado guarda as chaves na memória, e um reinício apaga as chaves e o extrato.
- O aviso ao cliente é só uma linha no banco: nenhum e-mail sai daqui.
- O console foi feito para rodar com uma instância só. Uma segunda não repete reenvios, mas pode gravar a mesma queda duas vezes no histórico.
- Os totais de pedidos leem a tabela inteira, e nada apaga falhas antigas. Serve para este tamanho.

## Por onde começar a ler

- [OrderCreatedConsumer.cs](src/BillingWorker/OrderCreatedConsumer.cs): a cobrança, que pode recomeçar depois de uma queda em qualquer linha.
- [ResendRunner.cs](src/AdminApi/Resending/ResendRunner.cs): uma transação por mensagem, aberta até o broker confirmar.
- [Diagnosis.cs](src/AdminApi/Situation/Diagnosis.cs): as regras que decidem o que a tela diz, sem relógio, rede nem banco.
- [BillingTests.cs](tests/IntegrationTests/BillingTests.cs): as quedas no meio de uma cobrança.

## Mexer no código

Com .NET 10 e Node 24.15 ou mais novo. As portas são as mesmas do sistema inteiro, então derrube-o antes com `docker compose down`.

```
docker compose up -d --wait rabbitmq postgres jaeger
dotnet test

cd front
npm ci
npm test
cd ..
```

Cada serviço em `src/` roda com `dotnet run`, e o console com `npm run dev`, em http://localhost:5173.

O teste no navegador precisa de tudo no ar:

```
docker compose up --build --wait
cd front
npx playwright install chromium
npm run e2e
```

Licença [MIT](LICENSE).
