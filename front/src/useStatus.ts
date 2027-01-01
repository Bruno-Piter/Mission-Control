import { useQuery } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { getStatus } from "./api";

const TOO_OLD = 6_000;

/** The latest look at the system, and whether it is too old to decide anything on. */
export function useStatus() {
  const { data: status, refetch } = useQuery({
    queryKey: ["status"],
    queryFn: ({ signal }) => getStatus(signal),
    refetchInterval: 1_000,
    refetchIntervalInBackground: true,
  });

  // Counted from when the sample last changed, by the clock of this browser. A console that keeps
  // answering with the same sample has stopped looking, and its clock may not agree with ours.
  const at = status?.at ?? "never";
  const [expired, setExpired] = useState<string>();
  useEffect(() => {
    const timer = setTimeout(() => setExpired(at), TOO_OLD);
    return () => clearTimeout(timer);
  }, [at]);

  return { status, lost: expired === at, retry: () => void refetch() };
}
