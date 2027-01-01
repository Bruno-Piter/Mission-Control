import { Component, type ReactNode } from "react";
import type { Situation } from "../text/situation";
import { useTab } from "../useTab";
import { Headline } from "./Headline";

const broken: Situation = {
  lamp: "lost",
  word: "Sem dados",
  sentence: "Esta tela parou por um erro.",
  detail: "Os serviços e os reenvios não dependem dela.",
  title: "Sem dados",
};

/** React removes the whole page when one part of it cannot be drawn, and would leave it blank. */
export class Boundary extends Component<{ children: ReactNode }> {
  state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  render() {
    return this.state.failed ? <Broken /> : this.props.children;
  }
}

function Broken() {
  useTab(broken);
  return (
    <main>
      {/* Back to the start, because what was open may be what it could not draw. */}
      <Headline situation={broken} retry={() => window.location.assign("/")} />
    </main>
  );
}
