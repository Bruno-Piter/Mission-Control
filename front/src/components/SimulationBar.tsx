import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { getSimulation, NotFound, runSimulation, type Scenario } from "../api";
import { ledger, scenarios } from "../text/simulation";
import { useAction } from "../useAction";
import { openOrder } from "../usePlace";
import css from "./SimulationBar.module.css";

/** An installation without a simulated provider does not have it. */
export function SimulationBar() {
  const { data: simulation, error } = useQuery({
    queryKey: ["simulation"],
    queryFn: ({ signal }) => getSimulation(signal),
    refetchInterval: ({ state }) => (state.error instanceof NotFound ? false : 2_000),
  });
  const [example, setExample] = useState<string>();
  const run = useAction(async (scenario: Scenario) => {
    const { orders } = await runSimulation(scenario);
    // Going back to normal sends none, and the example is still one of the earlier ones.
    if (orders[0]) setExample(orders[0]);
  });
  if (!simulation) return null;

  return (
    <section className={css.bar} aria-labelledby="simulation">
      <h2 id="simulation">Simulação</h2>
      {Object.entries(scenarios).map(([scenario, { button }]) => (
        <button
          key={scenario}
          type="button"
          aria-current={scenario === simulation.scenario || undefined}
          disabled={run.isPending}
          onClick={() => run.mutate(scenario as Scenario)}
        >
          {button}
        </button>
      ))}
      <div className={css.notes}>
        {run.error ? (
          <p role="alert">A simulação não foi confirmada. Se ela envia pedidos, parte deles pode ter saído.</p>
        ) : (
          <p>
            {simulation.ledger.calls === 0
              ? "Não faz parte do console. Os três primeiros enviam 12 pedidos; o último só conserta o provedor."
              : scenarios[simulation.scenario].effect}
          </p>
        )}
        {example && (
          <button type="button" className="link" onClick={() => openOrder(example)}>
            Abrir um dos pedidos
          </button>
        )}
        <p>{error ? "Sem leitura do extrato agora." : `Extrato do provedor: ${ledger(simulation)}`}</p>
      </div>
    </section>
  );
}
