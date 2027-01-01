import type { ComponentProps } from "react";

/**
 * A button that can be off for a while. Chromium takes the focus away from a disabled one and does
 * not give it back, so this one only says that it is off and ignores the click.
 */
export const Action = ({ off, onClick, ...props }: { off?: boolean } & ComponentProps<"button">) => (
  <button type="button" {...props} aria-disabled={off || undefined} onClick={off ? undefined : onClick} />
);
