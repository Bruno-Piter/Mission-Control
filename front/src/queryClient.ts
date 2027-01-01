import { QueryClient } from "@tanstack/react-query";

export const createQueryClient = () =>
  new QueryClient({
    defaultOptions: {
      // The next look is always a second away, so a retry would only get in its way. And the
      // console runs on localhost, where "the browser is offline" means nothing.
      queries: { retry: false, networkMode: "always" },
      mutations: { retry: false, networkMode: "always" },
    },
  });
