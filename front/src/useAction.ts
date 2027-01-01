import { useMutation, useQueryClient } from "@tanstack/react-query";

/** Asks the server for something and then, whatever the answer was, looks at everything again. */
export function useAction<Input = void, Result = unknown>(action: (input: Input) => Promise<Result>) {
  const client = useQueryClient();
  return useMutation({ mutationFn: action, onSettled: () => client.invalidateQueries() });
}
